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
using System.Net.Http.Headers;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace System.Rests;

/// <summary>
/// Builds the HTTP request message of a REST request: request interceptors, then the request composers, both resolved for
/// each request from the caller's services (<see cref="RestRequestContext.Services"/>, the scope that resolved the
/// <see cref="RestClient"/>). Nothing request-dependent is held by the factory, which is registered as a singleton.
/// </summary>
/// <remarks>Interceptors can short-circuit the build by marking the context as aborted. A request with no part to
/// compose (no parameters, no body) needs no composer.</remarks>
/// <param name="logger">An optional logger; a no-op logger when not specified.</param>
public sealed partial class RestRequestFactory(ILogger<RestRequestFactory>? logger = null) : IRestRequestFactory
{
	private static readonly object s_secured = true;

	private readonly ILogger<RestRequestFactory> _logger = logger ?? NullLogger<RestRequestFactory>.Instance;

	/// <inheritdoc />
	/// <remarks>
	/// <para>The message of the context is configured first (method, URI, Accept), so request interceptors write into the
	/// message that is sent. Composers then fill it. If an interceptor or a composer fails, the message and any content
	/// already attached to it are disposed.</para>
	/// </remarks>
	/// <exception cref="ArgumentException">The context carries no <see cref="RestRequestContext.Services"/>.</exception>
	/// <exception cref="RestConfigurationException">The request's <see cref="RestAttribute.Location"/> or
	/// <see cref="RestAttribute.BodyFormat"/> disagrees with the interfaces it implements, it implements several body
	/// interfaces, its path is not a valid URI, it has parts to send that no registered composer handles, or a composer or
	/// interceptor cannot be built by the container (no JSON serializer context, for example).</exception>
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

		RestLocationValidation.Validate(context.Request, context.Attribute);

		try
		{
			Configure(context.Message, context.Attribute);

			await ExecuteRequestInterceptorsAsync(context, services, cancellationToken).ConfigureAwait(false);
			if (context.IsAborted)
			{
				// Owned by the returned request, which the caller disposes; never a shared instance.
				return new RestRequest { HttpRequestMessage = context.Message };
			}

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

			cancellationToken.ThrowIfCancellationRequested();

			return new RestRequest { HttpRequestMessage = FinalizeHttpRequestMessage(context) };
		}
		catch
		{
			context.Message.Dispose();
			throw;
		}
	}

	private static void Configure(HttpRequestMessage message, RestAttribute attribute)
	{
		ArgumentNullException.ThrowIfNull(attribute);

		string path = string.IsNullOrWhiteSpace(attribute.Path) ? "/" : attribute.Path;

		if (!Uri.TryCreate(path, UriKind.RelativeOrAbsolute, out Uri? requestUri))
		{
			throw new RestConfigurationException($"The REST path '{path}' is not a valid URI.");
		}

		message.Method = ResolveHttpMethod(attribute.Method);
		message.RequestUri = requestUri;

		// No Accept-Language by default: the culture of the calling thread is rarely what a request should
		// negotiate. AddXRestAcceptLanguage() opts in, with the UI culture.
		// A list with qualities ("application/json, text/plain;q=0.5") is parsed as a list; an invalid value is a
		// configuration error, not a 400, since nothing was sent.
		if (!message.Headers.Accept.TryParseAdd(attribute.Accept))
		{
			throw new RestConfigurationException($"The Accept value '{attribute.Accept}' is not a valid list of media types.");
		}
	}

	private static HttpRequestMessage FinalizeHttpRequestMessage(RestRequestContext context)
	{
		if (context.Message.Content is not null && context.Message.Content.Headers.ContentType is null)
		{
			context.Message.Content.Headers.ContentType = RequestBuilders.RestComposition.MediaType(context.Attribute.ContentType);
		}

		// Explicit credentials (IRestBasicAuthentication, RequiresAuthentication, an interceptor) win: the request is
		// flagged for RestAuthorizationHandler only when there is no Authorization header to keep.
		if (!context.Attribute.IsSecured || context.Message.Headers.Authorization?.Parameter is { Length: > 0 })
		{
			return context.Message;
		}

		// One boxed value for every secured request, read back by RestAuthorizationHandler as a bool.
		((IDictionary<string, object?>)context.Message.Options)[nameof(RestAttribute.IsSecured)] = s_secured;

		context.Message.Headers.Authorization ??= new AuthenticationHeaderValue(context.Attribute.Scheme);

		return context.Message;
	}

	private static HttpMethod ResolveHttpMethod(RestSettings.Method method) =>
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

	private async ValueTask ExecuteRequestInterceptorsAsync(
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

			await interceptor
				.InterceptAsync(context, cancellationToken)
				.ConfigureAwait(false);

			if (context.IsAborted)
			{
				// An abort stops the pipeline: no later interceptor runs, nothing is sent.
				LogInterceptorShortCircuit(_logger, context.Request.Name, interceptor.GetType().Name);
				break;
			}
		}
	}

	[LoggerMessage(EventId = 6, Level = LogLevel.Debug, Message = "Request {RequestName} short-circuited by interceptor {InterceptorType}")]
	private static partial void LogInterceptorShortCircuit(ILogger logger, string requestName, string interceptorType);
}
