/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace System.Rests;

/// <summary>
/// Builds the HTTP request message of a REST request: the request composers, then the request interceptors, both
/// resolved for each request from the caller's services (<see cref="RestRequestContext.Services"/>, the scope that
/// resolved the <see cref="RestClient"/>). Nothing request-dependent is held by the factory, which is registered as a
/// singleton.
/// </summary>
/// <remarks>An interceptor sees the message as it is sent, and can answer in place of the server by returning a
/// response. A request with no part to compose (no parameters, no body) needs no composer.</remarks>
/// <param name="logger">An optional logger; a no-op logger when not specified.</param>
public sealed partial class RestRequestFactory(ILogger<RestRequestFactory>? logger = null) : IRestRequestFactory
{
	// The last plan per request type: a generated request type has one static attribute, planned once; a type whose
	// attribute builder returns a new attribute per send replaces its entry, which never grows. A built definition keeps
	// its own plan.
	private static readonly ConcurrentDictionary<Type, RestRequestPlan> s_plans = new();

	private readonly ILogger<RestRequestFactory> _logger = logger ?? NullLogger<RestRequestFactory>.Instance;

	/// <inheritdoc />
	/// <remarks>
	/// <para>The message of the context is configured first (method, URI, Accept), the composers fill it, it is
	/// completed (content type, authorization flag), and the request interceptors then see it as it is sent. If a
	/// composer or an interceptor fails, the message and any content already attached to it are disposed.</para>
	/// </remarks>
	/// <exception cref="ArgumentException">The context carries no <see cref="RestRequestContext.Services"/>, or a path
	/// value is null, empty, "." or "..".</exception>
	/// <exception cref="RestConfigurationException">The request's <see cref="RestAttribute.Location"/> or
	/// <see cref="RestAttribute.BodyFormat"/> disagrees with the interfaces it implements, it implements several body
	/// interfaces, its path is not a valid URI, it has parts to send that no registered composer handles, or a composer or
	/// interceptor cannot be built by the container (no JSON serializer context, for example).</exception>
	/// <exception cref="InvalidOperationException">The composed path still holds a <c>{placeholder}</c>.</exception>
	[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
		Justification = "The message is returned to the caller inside the RestRequest, which disposes it; it is disposed here on every failure path.")]
	public async ValueTask<RestRequest> CreateRequestAsync(
		RestRequestContext context,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(context);
		IServiceProvider services = context.Services
			?? throw new ArgumentException(
				$"The context carries no {nameof(RestRequestContext.Services)}: composers and interceptors are resolved from the " +
				"caller's services, which RestClient sets.", nameof(context));

		try
		{
			Configure(context.Message, PlanOf(context));

			// Resolved from the caller's services: a composer registered as scoped or transient is never shared. Each one is
			// asked just before it would run, so it sees what the earlier composers wrote.
			IRestRequestComposer[] requestComposers = RestOrdering.ResolveSorted<IRestRequestComposer>(
				services, static composer => composer.Order);

			cancellationToken.ThrowIfCancellationRequested();

			bool composed = false;
			foreach (IRestRequestComposer composer in requestComposers)
			{
				if (!composer.CanCompose(context))
				{
					continue;
				}

				composed = true;
				await composer.ComposeAsync(context, cancellationToken).ConfigureAwait(false);
			}

			if (!composed && RestLocationValidation.HasParts(context.Request))
			{
				throw new RestConfigurationException(
					$"No request composer handles the request '{context.Request.GetType().Name}', which has values to send: " +
					"register the composers with AddXRestRequestComposers().");
			}

			FinalizeHttpRequestMessage(context);
			cancellationToken.ThrowIfCancellationRequested();

			// Last: an interceptor sees the message as it is sent, and a response it returns is the outcome.
			RestResponse? response = await ExecuteRequestInterceptorsAsync(context, services, cancellationToken)
				.ConfigureAwait(false);

			// Owned by the returned request, which the caller disposes; never a shared instance.
			return new RestRequest { HttpRequestMessage = context.Message, Response = response };
		}
		catch
		{
			context.Message.Dispose();
			throw;
		}
	}

	/// <summary>The plan of the context's attribute. A request type's plan is kept for its attribute, the location rules
	/// checked when it is made; a built definition (whose location follows from what it carries) keeps the plan of its
	/// fixed attribute, and the attribute it computes for one send is planned for that send.</summary>
	private static RestRequestPlan PlanOf(RestRequestContext context)
	{
		RestAttribute attribute = context.Attribute ?? throw new ArgumentNullException(nameof(context), "The context carries no attribute.");
		if (context.Request is RequestBuilders.RestRequestDefinition definition)
		{
			if (definition.IsPerSend)
			{
				return new RestRequestPlan(attribute);
			}

			RestRequestPlan? kept = definition.Plan;
			if (kept is null || !ReferenceEquals(kept.Attribute, attribute))
			{
				definition.Plan = kept = new RestRequestPlan(attribute);
			}

			return kept;
		}

		Type requestType = context.Request.GetType();
		if (s_plans.TryGetValue(requestType, out RestRequestPlan? plan) && ReferenceEquals(plan.Attribute, attribute))
		{
			return plan;
		}

		RestLocationValidation.Validate(context.Request, attribute);
		plan = new RestRequestPlan(attribute);
		s_plans[requestType] = plan;
		return plan;
	}

	private static void Configure(HttpRequestMessage message, RestRequestPlan plan)
	{
		message.Method = plan.Method;
		message.RequestUri = plan.RequestUri;

		// Checked when planned: added as the text the parsed list gives, without parsing it again.
		if (plan.Accept is not null)
		{
			_ = message.Headers.TryAddWithoutValidation(RestRequestPlan.AcceptHeader, plan.Accept);
		}
	}

	/// <summary>Wraps the composed body in the compressed content of <see cref="RestAttribute.ContentEncoding"/>, which
	/// carries the body's headers (its content type) and sets <c>Content-Encoding</c>; the uncompressed body is kept in the
	/// message options for a retry and the body log.</summary>
	[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
		Justification = "The compressed content becomes the message content, which the message disposes (and, through it, the body it wraps).")]
	private static void Compress(RestRequestContext context)
	{
		RestSettings.ContentEncoding encoding = context.Attribute!.ContentEncoding;
		if (encoding == RestSettings.ContentEncoding.None || context.Message.Content is not { } body)
		{
			return;
		}

		HttpContent compressed = encoding switch
		{
			RestSettings.ContentEncoding.GZip => new GZipCompressedContent(body, IO.Compression.CompressionLevel.Fastest),
			RestSettings.ContentEncoding.Brotli => new BrotliCompressedContent(body, IO.Compression.CompressionLevel.Fastest),
			RestSettings.ContentEncoding.Zstandard => new ZstandardCompressedContent(body, IO.Compression.CompressionLevel.Fastest),
			_ => throw new RestConfigurationException(
				$"The content encoding '{encoding}' of the request '{context.Request.GetType().Name}' is not one of RestSettings.ContentEncoding."),
		};

		context.Message.Content = compressed;
		context.Message.Options.Set(RestMessageOptions.UncompressedBody, body);
	}

	private static void FinalizeHttpRequestMessage(RestRequestContext context)
	{
		// A placeholder no value replaced would be sent as it is, to a resource the server does not have. Only the
		// path is checked: a brace in the query or the fragment is data.
		if (context.Message.RequestUri?.OriginalString is { } uri && uri.Contains('{', StringComparison.Ordinal))
		{
			int end = uri.AsSpan().IndexOfAny('?', '#');
			ReadOnlySpan<char> path = end < 0 ? uri : uri.AsSpan(0, end);
			ValueMatch match = default;
			foreach (ValueMatch found in Placeholder().EnumerateMatches(path))
			{
				match = found;
				break;
			}

			if (match.Length > 0)
			{
				throw new InvalidOperationException(
					$"The path of the request '{context.Request.GetType().Name}' still holds the placeholder {path.Slice(match.Index, match.Length)}: " +
					"give it a value (IRestPathString, WithPathParameter) or remove it from the path.");
			}
		}

		if (context.Message.Content is { } content && !content.Headers.NonValidated.Contains(RestRequestPlan.ContentTypeHeader))
		{
			RequestBuilders.RestComposition.SetContentType(context, content, addCharSet: false);
		}

		Compress(context);

		// A POST or PATCH that can be sent again carries one key for all its attempts, so that the server applies it
		// once.
		if (context.Options?.Retry?.IdempotencyKeyHeader is { Length: > 0 } keyHeader
			&& (context.Message.Method == HttpMethod.Post || context.Message.Method == HttpMethod.Patch)
			&& !context.Message.Headers.NonValidated.Contains(keyHeader)
			&& RestReplay.IsReplayable(context.Message))
		{
			_ = context.Message.Headers.TryAddWithoutValidation(keyHeader, Guid.NewGuid().ToString("D", CultureInfo.InvariantCulture));
		}

		// A secured request without an Authorization header of its own is only flagged, with its scheme: the client's
		// token provider writes the header (RestAuthorizationHandler). Without one the message goes out as it is, and
		// the HttpClient's default Authorization header applies. Credentials the request carries are sent as given.
		if (context.Attribute.IsSecured && context.Message.Headers.Authorization is null)
		{
			context.Message.Options.Set(RestMessageOptions.SecuredScheme, context.Attribute.Scheme);
		}
	}

	internal static HttpMethod ResolveHttpMethod(RestSettings.Method method) =>
		method switch
		{
			RestSettings.Method.GET => HttpMethod.Get,
			RestSettings.Method.POST => HttpMethod.Post,
			RestSettings.Method.PUT => HttpMethod.Put,
			RestSettings.Method.DELETE => HttpMethod.Delete,
			RestSettings.Method.HEAD => HttpMethod.Head,
			RestSettings.Method.PATCH => HttpMethod.Patch,
			RestSettings.Method.OPTIONS => HttpMethod.Options,
			RestSettings.Method.TRACE => HttpMethod.Trace,
			RestSettings.Method.CONNECT => HttpMethod.Connect,
			_ => throw new ArgumentOutOfRangeException(nameof(method), method, "Unsupported HTTP method.")
		};

	private async ValueTask<RestResponse?> ExecuteRequestInterceptorsAsync(
		 RestRequestContext context,
		 IServiceProvider services,
		 CancellationToken cancellationToken)
	{
		// Interceptors are registered as transient and may hold per-caller state: resolved for this
		// request from the caller's services, never captured once in this singleton.
		IRestRequestInterceptor[] interceptors = RestOrdering.ResolveSorted<IRestRequestInterceptor>(
			services, static interceptor => interceptor.Order);

		foreach (IRestRequestInterceptor interceptor in interceptors)
		{
			cancellationToken.ThrowIfCancellationRequested();

			if (await interceptor.InterceptAsync(context, cancellationToken).ConfigureAwait(false) is { } response)
			{
				// A response stops the pipeline: no later interceptor runs, nothing is sent.
				LogInterceptorShortCircuit(_logger, context.Request.Name, interceptor.GetType().Name);
				return response;
			}
		}

		return null;
	}

	[LoggerMessage(EventId = 6, Level = LogLevel.Debug, Message = "Request {RequestName} answered by interceptor {InterceptorType}")]
	private static partial void LogInterceptorShortCircuit(ILogger logger, string requestName, string interceptorType);

	// A {placeholder} of a path: a name between braces, without a brace or a slash in it.
	[GeneratedRegex(@"\{[^{}/]+\}", RegexOptions.CultureInvariant)]
	private static partial Regex Placeholder();
}

/// <summary>
/// What a request sends that its attribute fixes: the method, the URI of its path and the <c>Accept</c> list, each checked
/// once and kept as the text that is sent. The content type is checked when a body needs it
/// (<see cref="RequestBuilders.RestComposition.ContentTypeText"/>).
/// </summary>
internal sealed class RestRequestPlan
{
	internal const string AcceptHeader = "Accept";
	internal const string ContentTypeHeader = "Content-Type";

	// The Accept values attributes carry, as sent: few and repeated (application/json, mostly).
	// ponytail: capped at 256 values, beyond which a value is parsed per plan; a keyed LRU if an application has more.
	private static readonly ConcurrentDictionary<string, string> s_acceptTexts = new(StringComparer.Ordinal);
	private const int MaxKeptTexts = 256;

	/// <exception cref="RestConfigurationException">The path is not a valid URI or the Accept value is not a list of
	/// media types; nothing is kept, so every send throws.</exception>
	internal RestRequestPlan(RestAttribute attribute)
	{
		Attribute = attribute;
		string path = string.IsNullOrWhiteSpace(attribute.Path) ? "/" : attribute.Path;
		RequestUri = Uri.TryCreate(path, UriKind.RelativeOrAbsolute, out Uri? requestUri)
			? requestUri
			: throw new RestConfigurationException($"The REST path '{path}' is not a valid URI.");
		Method = RestRequestFactory.ResolveHttpMethod(attribute.Method);
		string accept = AcceptText(attribute.Accept);
		Accept = accept.Length == 0 ? null : accept;
	}

	/// <summary>The attribute planned.</summary>
	internal RestAttribute Attribute { get; }

	internal Uri RequestUri { get; }

	internal HttpMethod Method { get; }

	/// <summary>The Accept list as sent; <see langword="null"/> when the attribute's value lists nothing.</summary>
	internal string? Accept { get; }

	/// <summary>The text of an Accept list as its parsed value writes it; empty when it lists nothing.</summary>
	/// <remarks>No Accept-Language by default: the culture of the calling thread is rarely what a request should
	/// negotiate. AddXRestAcceptLanguage() opts in, with the UI culture. A list with qualities ("application/json,
	/// text/plain;q=0.5") is parsed as a list; an invalid value is a configuration error, not a 400, since nothing was
	/// sent.</remarks>
	/// <exception cref="RestConfigurationException">The value is not a list of media types.</exception>
	private static string AcceptText(string value)
	{
		if (s_acceptTexts.TryGetValue(value, out string? text))
		{
			return text;
		}

		using var probe = new HttpRequestMessage();
		if (!probe.Headers.Accept.TryParseAdd(value))
		{
			throw new RestConfigurationException($"The Accept value '{value}' is not a valid list of media types.");
		}

		text = probe.Headers.Accept.ToString();
		if (s_acceptTexts.Count < MaxKeptTexts)
		{
			_ = s_acceptTexts.TryAdd(value, text);
		}

		return text;
	}
}
