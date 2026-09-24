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
using System.Collections;
using System.Net;
using System.Results;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace System.Rests;

/// <summary>
/// Provides a client for sending HTTP requests and receiving HTTP responses from a RESTful service using customizable
/// request and response builders.
/// </summary>
/// <remarks>This client is designed for extensibility and can be customized through the use of different request
/// and response builders, as well as attribute providers. It supports configurable timeouts and integrates with logging
/// frameworks for monitoring and diagnostics.</remarks>
/// <param name="requestBuilder">The builder responsible for constructing HTTP requests based on the provided request context.</param>
/// <param name="responseBuilder">The builder responsible for constructing HTTP responses from the received response context.</param>
/// <param name="httpClient">The HttpClient instance used to send HTTP requests and receive responses.</param>
/// <param name="attributeProvider">The provider that supplies REST attributes for the request, influencing how the request is constructed.</param>
/// <param name="options">Optional settings for configuring the RestClient's behavior, such as request timeouts.</param>
/// <param name="logger">An optional logger for logging information, warnings, and errors during request processing.</param>
public partial class RestClient(
	IRestRequestFactory requestBuilder,
	IRestResponseFactory responseBuilder,
	HttpClient httpClient,
	IRestAttributeProvider attributeProvider,
	IOptions<RestClientOptions>? options = null,
	ILogger<RestClient>? logger = null) : IRestClient
{
	private readonly IRestAttributeProvider _attributeProvider = attributeProvider;
	private readonly RestClientOptions _options = options?.Value ?? new RestClientOptions();
	private readonly IServiceProvider? _serviceProvider;

	/// <summary>
	/// Initializes a new instance of the <see cref="RestClient"/> class with the services of the
	/// caller, which request builders and attribute factories resolve their values from.
	/// </summary>
	/// <remarks>
	/// This is the constructor the container uses. <paramref name="serviceProvider"/> is the scope that
	/// resolved the client, so a factory reading the current user's token or a per-tenant path sees the
	/// caller's services rather than the root's.
	/// </remarks>
	/// <param name="requestBuilder">The builder responsible for constructing HTTP requests.</param>
	/// <param name="responseBuilder">The builder responsible for constructing HTTP responses.</param>
	/// <param name="httpClient">The HttpClient instance used to send HTTP requests.</param>
	/// <param name="attributeProvider">The provider that supplies REST attributes for the request.</param>
	/// <param name="serviceProvider">The services of the caller.</param>
	/// <param name="options">Optional settings for configuring the RestClient's behavior.</param>
	/// <param name="logger">An optional logger.</param>
	[ActivatorUtilitiesConstructor]
	public RestClient(
		IRestRequestFactory requestBuilder,
		IRestResponseFactory responseBuilder,
		HttpClient httpClient,
		IRestAttributeProvider attributeProvider,
		IServiceProvider serviceProvider,
		IOptions<RestClientOptions>? options = null,
		ILogger<RestClient>? logger = null)
		: this(requestBuilder, responseBuilder, httpClient, attributeProvider, options, logger)
	{
		ArgumentNullException.ThrowIfNull(serviceProvider);
		_serviceProvider = serviceProvider;
	}

	// RestClientOptions.EnableLogging was never read, so the client logged regardless of it. Resolving
	// to the null logger when disabled makes the setting real without threading a check through every
	// call site.
	private readonly ILogger<RestClient> _logger =
		(options?.Value ?? new RestClientOptions()).EnableLogging
			? logger ?? NullLogger<RestClient>.Instance
			: NullLogger<RestClient>.Instance;

	/// <inheritdoc />
	public HttpClient HttpClient => httpClient;

	/// <inheritdoc />
	public async Task<RestResponse> SendAsync<TRestRequest>(TRestRequest request,
		CancellationToken cancellationToken = default)
		where TRestRequest : class, IRestRequest
	{
		ArgumentNullException.ThrowIfNull(request);

		// The caller's services, or failing that the attribute provider's, for a client constructed by
		// hand. Resolved before the try: a request that cannot be built is a programming error to
		// surface, not a failed HTTP exchange to report as a status code.
		IServiceProvider? services = _serviceProvider
			?? (_attributeProvider as RestAttributeProvider)?.ServiceProvider;

		// A request from RestRequestBuilder is shared and immutable; the values its factories compute
		// belong to this send only, so it is replaced by its per-send snapshot.
		IRestRequest sendRequest = request is RequestBuilders.RestRequestDefinition definition
			? definition.Resolve(services)
			: request;

		// Create a linked cancellation token with timeout.
		// Not a 'using': a streaming response transfers this source to the caller, because its token
		// is handed to a lazy enumerable that is consumed long after this method returns. Disposing it
		// here made every registration on that token throw ObjectDisposedException.
		CancellationTokenSource? timeoutCts = null;

		try
		{
			timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			timeoutCts.CancelAfter(_options.Timeout);

			RestAttribute attribute = services is null
				? _attributeProvider.GetRestAttribute(sendRequest)
				: _attributeProvider.GetRestAttribute(sendRequest, services);

			RestRequestContext requestContext = new()
			{
				Attribute = attribute,
				Message = new(),
				Request = sendRequest,
				IsAborted = false,
				Services = services
			};

			using RestRequest restRequest = await requestBuilder
				.CreateRequestAsync(requestContext, timeoutCts.Token)
				.ConfigureAwait(false);

			if (requestContext.IsAborted)
			{
				LogRequestFailed(_logger, new OperationCanceledException("Request was aborted by a request interceptor."), request.Name);
				return new RestResponse
				{
					Version = httpClient.DefaultRequestVersion,
					Result = Result.Failure(HttpStatusCode.RequestTimeout)
						.WithException(new OperationCanceledException("Request was aborted by a request interceptor.")),
				};
			}

			LogLevel logLevel = ToLogLevel(_options.LogLevel);

			LogSendingRequest(_logger, logLevel, restRequest.HttpRequestMessage.Method,
				restRequest.HttpRequestMessage.RequestUri, request.Name);

			if (_options.LogRequestBody)
			{
				if (await ReadBodyForLoggingAsync(
					restRequest.HttpRequestMessage.Content,
					_options.MaxLoggedBodyLength,
					timeoutCts.Token).ConfigureAwait(false) is { } requestBody)
				{
					LogRequestBody(_logger, logLevel, request.Name, requestBody);
				}
			}

			bool isStreaming = sendRequest is IRestRequestStream or IRestRequestStreamPaged;

			// Do not use 'using' here: streaming requests (IRestRequestStream,
			// IRestRequestStreamPaged) return lazy enumerables that read from the
			// response content stream. Disposing the HttpResponseMessage eagerly
			// would close the stream before the caller can consume the data.
			//
			// ResponseHeadersRead is what makes streaming actually stream. The default
			// (ResponseContentRead) buffers the entire body before SendAsync returns, so a
			// "streaming" request was fully materialised in memory at the transport layer
			// before the first element ever reached the caller.
			HttpResponseMessage response = await httpClient
				.SendAsync(
					restRequest.HttpRequestMessage,
					isStreaming ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead,
					timeoutCts.Token)
				.ConfigureAwait(false);

			bool disposeResponse = true;
			try
			{
				RestResponseContext responseContext = new()
				{
					Message = response,
					Request = sendRequest,
					IsAborted = requestContext.IsAborted,
					Services = services
				};

				RestResponse restResponse = await responseBuilder
					.CreateResponseAsync(responseContext, timeoutCts.Token)
					.ConfigureAwait(false);

				LogReceivedResponse(_logger, logLevel, restResponse.Result.StatusCode, request.Name);

				// Never for a streaming response: reading the body to log it would consume the very
				// stream the caller is about to enumerate.
				if (_options.LogResponseBody && !isStreaming)
				{
					if (await ReadBodyForLoggingAsync(
						response.Content,
						_options.MaxLoggedBodyLength,
						timeoutCts.Token).ConfigureAwait(false) is { } responseBody)
					{
						LogResponseBody(_logger, logLevel, request.Name, responseBody);
					}
				}

				// For streaming requests the response and its timeout source must outlive this
				// method, so they are transferred to the returned RestResponse, which disposes
				// them. The timeout timer is also stopped: it was scoped to obtaining the
				// response, and leaving it armed would cancel a long-running stream mid-read.
				if (isStreaming)
				{
					timeoutCts.CancelAfter(Timeout.InfiniteTimeSpan);

					restResponse.TakeOwnershipOf(response);
					restResponse.TakeOwnershipOf(timeoutCts);

					disposeResponse = false;

					// Ownership has moved to the response; clearing the local keeps the finally
					// block below from double-disposing it.
					timeoutCts = null;
				}

				// A composer that hands out a view over the content (a binary body's stream) takes the
				// response over; disposing it here would close that stream before the caller reads it.
				if (restResponse.Owns(response))
				{
					disposeResponse = false;
				}

				return restResponse;
			}
			finally
			{
				if (disposeResponse)
				{
					response.Dispose();
				}
			}
		}
		catch (OperationCanceledException)
			when (timeoutCts is { IsCancellationRequested: true } && !cancellationToken.IsCancellationRequested)
		{
			// Timeout occurred (not user cancellation)
			LogRequestTimeout(_logger, request.Name, _options.Timeout);

			return new RestResponse
			{
				Version = httpClient.DefaultRequestVersion,
				Result = Result.Failure(HttpStatusCode.RequestTimeout)
					.WithException(new TimeoutException($"Request timed out after {_options.Timeout}.")),
			};
		}
		catch (Exception exception)
			when (exception is not ArgumentNullException
				and not RestConfigurationException
				&& !(exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
		{
			// Not caught: a configuration error, which is a programming error to fix and not an HTTP status
			// to handle, and the caller's own cancellation, which is the caller's decision. Both used to
			// come back as failure results (405 or 500, and 504).
			LogRequestFailed(_logger, exception, request.Name);

			return new RestResponse
			{
				Version = httpClient.DefaultRequestVersion,
				// No request headers here: HttpClient.DefaultRequestHeaders typically holds the
				// Authorization header, and a Result's headers can be written to an HTTP response
				// (ResultHeaderWriter) - the caller's credentials would reach whoever reads it.
				Result = Result.Failure(GetFailureStatusCode(exception))
					.WithException(exception)
			};
		}
		finally
		{
			timeoutCts?.Dispose();
		}
	}


	/// <summary>
	/// Returns the status that reports <paramref name="exception"/>, raised by the client rather than returned by
	/// the server. The exception itself is attached to the failure result, so a caller can tell the two apart.
	/// </summary>
	/// <remarks>
	/// A transport failure used to be reported as <c>500 Internal Server Error</c>, as if the server had
	/// answered. It is now mapped from <see cref="HttpRequestException.HttpRequestError"/>: the server could not
	/// be reached (name resolution, connection, TLS, proxy tunnel) → <c>503 Service Unavailable</c>; it was
	/// reached but the exchange failed → <c>502 Bad Gateway</c>. An exception that carries a status code
	/// (<c>EnsureSuccessStatusCode</c>) keeps it.
	/// </remarks>
	private static HttpStatusCode GetFailureStatusCode(Exception exception) => exception switch
	{
		HttpRequestException { StatusCode: { } statusCode } => statusCode,
		HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError
			or HttpRequestError.ConnectionError
			or HttpRequestError.SecureConnectionError
			or HttpRequestError.ProxyTunnelError } => HttpStatusCode.ServiceUnavailable,
		HttpRequestException => HttpStatusCode.BadGateway,
		_ => exception.GetHttpStatusCode()
	};

	/// <summary>
	/// Maps the configured <see cref="RestLogLevel"/> onto the logging framework's level.
	/// </summary>
	private static LogLevel ToLogLevel(RestLogLevel level) => level switch
	{
		RestLogLevel.Trace => LogLevel.Trace,
		RestLogLevel.Debug => LogLevel.Debug,
		RestLogLevel.Information => LogLevel.Information,
		RestLogLevel.Warning => LogLevel.Warning,
		RestLogLevel.Error => LogLevel.Error,
		RestLogLevel.Critical => LogLevel.Critical,
		_ => LogLevel.None
	};

	/// <summary>
	/// Reads a body for logging, truncated to <see cref="RestClientOptions.MaxLoggedBodyLength"/>.
	/// </summary>
	/// <remarks>Returns null when there is nothing to read or the content cannot be buffered. Callers must
	/// not use this for a streaming response: reading the body would consume the stream the caller is
	/// about to enumerate.</remarks>
	private static async Task<string?> ReadBodyForLoggingAsync(
		HttpContent? content,
		int maxLength,
		CancellationToken cancellationToken)
	{
		if (content is null)
		{
			return null;
		}

		try
		{
			string body = await content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

			return body.Length <= maxLength ? body : string.Concat(body.AsSpan(0, maxLength), "…[truncated]");
		}
#pragma warning disable CA1031 // Diagnostics must never break the request they describe.
		catch (Exception)
#pragma warning restore CA1031
		{
			return null;
		}
	}

	[LoggerMessage(EventId = 1, Message = "Sending {Method} request to {Uri} for {RequestName}")]
	private static partial void LogSendingRequest(ILogger logger, LogLevel level, HttpMethod method, Uri? uri, string requestName);

	[LoggerMessage(EventId = 2, Message = "Received {StatusCode} response for {RequestName}")]
	private static partial void LogReceivedResponse(ILogger logger, LogLevel level, HttpStatusCode statusCode, string requestName);

	[LoggerMessage(EventId = 6, Message = "Request body for {RequestName}: {Body}")]
	private static partial void LogRequestBody(ILogger logger, LogLevel level, string requestName, string body);

	[LoggerMessage(EventId = 7, Message = "Response body for {RequestName}: {Body}")]
	private static partial void LogResponseBody(ILogger logger, LogLevel level, string requestName, string body);

	[LoggerMessage(EventId = 4, Level = LogLevel.Warning, Message = "Request {RequestName} timed out after {Timeout}")]
	private static partial void LogRequestTimeout(ILogger logger, string requestName, TimeSpan timeout);

	[LoggerMessage(EventId = 5, Level = LogLevel.Error, Message = "Request {RequestName} failed with exception")]
	private static partial void LogRequestFailed(ILogger logger, Exception exception, string requestName);
}
