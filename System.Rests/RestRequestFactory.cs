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
/// Provides a builder for constructing REST requests using a configurable set of composers and interceptors.
/// </summary>
/// <remarks>The RestRequestBuilder enables flexible and extensible construction of HTTP requests by applying a
/// pipeline of composers and interceptors. This design allows for customization of request creation, including
/// pre-processing, validation, and logging. A request that no composer handles (no parameters, no body) is sent as is.
/// Interceptors can short-circuit the request building process by marking the context as aborted.</remarks>
/// <param name="composers">An enumerable collection of request composers that define how to construct the REST request based on the provided
/// context. Cannot be null.</param>
/// <param name="logger">An optional logger used to record informational messages and errors during the request building process. If not
/// specified, a no-op logger is used.</param>
/// <param name="requestInterceptors">An optional enumerable collection of request interceptors that can inspect or modify the request context before the
/// request is built. Interceptors are executed in order of their specified priority.</param>
public sealed partial class RestRequestFactory(
	IEnumerable<IRestRequestComposer> composers,
	ILogger<RestRequestFactory>? logger = null,
	IEnumerable<IRestRequestInterceptor>? requestInterceptors = null) : IRestRequestFactory
{
	private readonly IRestRequestInterceptor[] _requestInterceptors = [.. (requestInterceptors ?? []).OrderBy(i => i.Order)];
	private readonly ILogger<RestRequestFactory> _logger = logger ?? NullLogger<RestRequestFactory>.Instance;
	private readonly IServiceProvider? _services;

	/// <summary>
	/// Initializes the factory registered by <c>AddXRestRequestFactory()</c>: composers and interceptors
	/// are resolved for each request, from the caller's services, or from <paramref name="services"/>
	/// when the request context carries none.
	/// </summary>
	/// <remarks>Nothing request-dependent is captured: this factory is a singleton, and a transient or
	/// scoped interceptor held in it would be shared by every caller.</remarks>
	internal RestRequestFactory(IServiceProvider services, ILogger<RestRequestFactory>? logger)
		: this([], logger, requestInterceptors: null) =>
		_services = services;

	/// <inheritdoc />
	/// <remarks>
	/// <para>The message is created first, so request interceptors write into the message that is sent — they
	/// used to run before it existed, and every header they set was discarded. Composers then fill it.</para>
	/// <para>A request that needs no composer (no parameters, no body) is sent as is. If an interceptor or a
	/// composer fails, the message and any content already attached to it are disposed.</para>
	/// </remarks>
	/// <exception cref="RestConfigurationException">The request's <see cref="RestAttribute.Location"/> or
	/// <see cref="RestAttribute.BodyFormat"/> disagrees with the interfaces it implements, or its path is not a
	/// valid URI.</exception>
	[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
		Justification = "The message is returned to the caller inside the RestRequest, which disposes it; it is disposed here on every failure path.")]
	public async ValueTask<RestRequest> CreateRequestAsync(
		RestRequestContext context,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(context);

		RestLocationValidation.Validate(context.Request, context.Attribute);

		HttpRequestMessage placeholder = context.Message;
		context.Message = InitializeHttpRequestMessage(context.Attribute);

		if (!ReferenceEquals(placeholder, context.Message))
		{
			placeholder?.Dispose();
		}

		try
		{
			await ExecuteRequestInterceptorsAsync(context, cancellationToken).ConfigureAwait(false);
			if (context.IsAborted)
			{
				// Owned by the returned request, which the caller disposes; never a shared instance.
				return new RestRequest { HttpRequestMessage = context.Message };
			}

			// From the caller's services when available: composers may be registered as scoped or
			// transient, and capturing them in this singleton would share one instance between callers.
			IServiceProvider? services = context.Services ?? _services;
			IEnumerable<IRestRequestComposer> available = services?.GetServices<IRestRequestComposer>() ?? composers;
			IRestRequestComposer[] requestComposers = [.. available.Where(c => c.CanCompose(context)).OrderBy(c => c.Order)];

			cancellationToken.ThrowIfCancellationRequested();

			foreach (IRestRequestComposer composer in requestComposers)
			{
				await composer.ComposeAsync(context, cancellationToken).ConfigureAwait(false);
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

	private static HttpRequestMessage InitializeHttpRequestMessage(RestAttribute attribute)
	{
		ArgumentNullException.ThrowIfNull(attribute);

		string path = string.IsNullOrWhiteSpace(attribute.Path) ? "/" : attribute.Path;

		if (!Uri.TryCreate(path, UriKind.RelativeOrAbsolute, out Uri? requestUri))
		{
			throw new RestConfigurationException($"The REST path '{path}' is not a valid URI.");
		}

		HttpRequestMessage message = new()
		{
			Method = ResolveHttpMethod(attribute.Method),
			RequestUri = requestUri
		};

		// No Accept-Language by default: the culture of the calling thread is rarely what a request should
		// negotiate. AddXRestAcceptLanguage() opts in, with the UI culture.
		message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(attribute.Accept));

		return message;
	}

	private static HttpRequestMessage FinalizeHttpRequestMessage(RestRequestContext context)
	{
		if (context.Message.Content is not null && context.Message.Content.Headers.ContentType is null)
		{
			context.Message.Content.Headers.ContentType
				= new MediaTypeHeaderValue(context.Attribute.ContentType);
		}

		if (!context.Attribute.IsSecured)
		{
			return context.Message;
		}

		context.Message.Options
			.Set(new HttpRequestOptionsKey<bool>(nameof(RestAttribute.IsSecured)), context.Attribute.IsSecured);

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
			RestSettings.Method.CONNECT => new HttpMethod(nameof(RestSettings.Method.CONNECT)),
			_ => throw new ArgumentOutOfRangeException(nameof(method), method, "Unsupported HTTP method.")
		};

	private async ValueTask ExecuteRequestInterceptorsAsync(
		 RestRequestContext context,
		 CancellationToken cancellationToken)
	{
		// Interceptors are registered as transient and may hold per-caller state: resolved for this
		// request from the caller's services, never captured once in this singleton.
		IRestRequestInterceptor[] interceptors = (context.Services ?? _services) is { } services
			? [.. services.GetServices<IRestRequestInterceptor>().OrderBy(i => i.Order)]
			: _requestInterceptors;

		foreach (IRestRequestInterceptor interceptor in interceptors)
		{
			cancellationToken.ThrowIfCancellationRequested();

			await interceptor
				.InterceptAsync(context, cancellationToken)
				.ConfigureAwait(false);

			if (context.IsAborted)
			{
				LogInterceptorShortCircuit(_logger, context.Request.Name, interceptor.GetType().Name);
			}
		}
	}

	[LoggerMessage(EventId = 6, Level = LogLevel.Debug, Message = "Request {RequestName} short-circuited by interceptor {InterceptorType}")]
	private static partial void LogInterceptorShortCircuit(ILogger logger, string requestName, string interceptorType);
}
