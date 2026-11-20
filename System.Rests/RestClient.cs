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
using System.Buffers;
using System.Collections;
using System.Net;
using System.Rests.ResponseBuilders;
using System.Results;
using System.Text;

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
/// <param name="serviceProvider">The services of the caller: the scope that resolved the client (the container passes it).
/// Attribute builders, the path, authentication and headers factories of a built request, composers, interceptors and
/// deserializers resolve from it, so that what they read (the current user's token, a tenant) is the caller's, never the
/// root's nor another caller's.</param>
/// <param name="options">Optional settings for configuring the RestClient's behavior, such as request timeouts.</param>
/// <param name="logger">An optional logger for logging information, warnings, and errors during request processing.</param>
/// <param name="timeProvider">The clock of the retry deadline and of the body read timeout;
/// <see cref="TimeProvider.System"/> when not specified.</param>
public partial class RestClient(
	IRestRequestFactory requestBuilder,
	IRestResponseFactory responseBuilder,
	HttpClient httpClient,
	IRestAttributeProvider attributeProvider,
	IServiceProvider serviceProvider,
	IOptions<RestClientOptions>? options = null,
	ILogger<RestClient>? logger = null,
	TimeProvider? timeProvider = null) : IRestClient
{
	private readonly IRestAttributeProvider _attributeProvider = attributeProvider;
	private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
	private readonly RestClientOptions _options = RestClientOptions.From(options);
	private readonly IServiceProvider _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));

	// RestLoggingOptions.EnableLogging: resolving to the null logger when disabled applies the setting
	// without threading a check through every call site.
	private readonly ILogger<RestClient> _logger =
		RestClientOptions.From(options).Logging.EnableLogging
			? logger ?? NullLogger<RestClient>.Instance
			: NullLogger<RestClient>.Instance;

	/// <inheritdoc />
	public HttpClient HttpClient => httpClient;

	/// <inheritdoc />
	public async Task<RestResponse> SendAsync<TRestRequest>(TRestRequest request,
		CancellationToken cancellationToken = default)
		where TRestRequest : IRestRequest
	{
		ArgumentNullException.ThrowIfNull(request);

		// A request from RestRequestBuilder is shared and immutable; the values its factories compute
		// belong to this send only, so it is replaced by its per-send snapshot.
		IRestRequest sendRequest = request is RequestBuilders.RestRequestDefinition definition
			? definition.Resolve(_serviceProvider)
			: request;

		// Not a 'using': a streaming response transfers this source to the caller, because its token
		// is handed to a lazy enumerable that is consumed long after this method returns. Disposing it
		// here would make every registration on that token throw ObjectDisposedException.
		CancellationTokenSource? timeoutCts = null;

		// Set while the request is composed: an ArgumentException or InvalidOperationException raised then is a
		// programming error in the request or the pipeline (an empty path value, a placeholder left in the path, a
		// failing composer or interceptor), thrown to the caller rather than returned as a failure.
		bool composing = false;

		try
		{
			timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
			timeoutCts.CancelAfter(_options.Timeout);

			// The end of the client's budget, read by the retry policy: a server asking to wait past it is answered at
			// once.
			DateTimeOffset? deadline = _options.Retry is not null && _options.Timeout != Timeout.InfiniteTimeSpan
				? _timeProvider.GetUtcNow() + _options.Timeout
				: null;

			composing = true;
			RestAttribute attribute = _attributeProvider.GetRestAttribute(sendRequest, _serviceProvider);

			RestRequestContext requestContext = new()
			{
				Attribute = attribute,
				// HttpClient.SendAsync(HttpRequestMessage) applies none of the client's defaults: the message takes
				// them.
				Message = new()
				{
					Version = httpClient.DefaultRequestVersion,
					VersionPolicy = httpClient.DefaultVersionPolicy,
				},
				Request = sendRequest,
				Options = _options,
				Services = _serviceProvider
			};

			using RestRequest restRequest = await requestBuilder
				.CreateRequestAsync(requestContext, timeoutCts.Token)
				.ConfigureAwait(false);
			composing = false;

			if (restRequest.Response is { } intercepted)
			{
				// A request interceptor answered in place of the server: nothing is sent.
				LogRequestShortCircuited(_logger, request.Name);
				return intercepted;
			}

			if (deadline is { } end)
			{
				restRequest.HttpRequestMessage.Options.Set(RestMessageOptions.Deadline, end);
			}

			RestLoggingOptions logging = _options.Logging;
			LogLevel logLevel = logging.LogLevel;

			// Checked first: the URI without its query is a new string, made only for an entry that is written.
			if (_logger.IsEnabled(logLevel))
			{
#pragma warning disable CA1873 // reported although IsEnabled(logLevel) guards the call: the analyzer does not match a level passed as an argument
				LogSendingRequest(_logger, logLevel, restRequest.HttpRequestMessage.Method,
					LoggedUri(restRequest.HttpRequestMessage.RequestUri, logging.LogQueryString), request.Name);
#pragma warning restore CA1873
			}

			bool isStreaming = sendRequest is IRestRequestStream or IRestRequestStreamPaged;

			// Bodies are read for a log only when it will be written: never with logging disabled (a null logger) or
			// the level off.
			bool logRequestBody = logging.LogRequestBody && _logger.IsEnabled(logLevel);
			bool logResponseBody = logging.LogResponseBody && !isStreaming && _logger.IsEnabled(logLevel);

			// A body of unknown length (a stream, chunked) is never read for a log: that would load the whole upload.
			// A compressed body is logged as it was composed (RestAttribute.ContentEncoding).
			HttpContent? loggedContent = restRequest.HttpRequestMessage.Options.TryGetValue(RestMessageOptions.UncompressedBody, out HttpContent? uncompressed)
				? uncompressed
				: restRequest.HttpRequestMessage.Content;
			if (logRequestBody
				&& loggedContent is { Headers.ContentLength: not null } requestContent
				&& await ReadBodyForLoggingAsync(requestContent, logging.MaxLoggedBodyLength, timeoutCts.Token)
					.ConfigureAwait(false) is { } requestBody)
			{
				LogRequestBody(_logger, logLevel, request.Name, requestBody);
			}

			// Do not use 'using' here: streaming requests (IRestRequestStream,
			// IRestRequestStreamPaged) return lazy enumerables that read from the
			// response content stream. Disposing the HttpResponseMessage eagerly
			// would close the stream before the caller can consume the data.
			//
			// ResponseHeadersRead for every send: the default (ResponseContentRead) buffers the entire body before
			// SendAsync returns, which would hold a stream or a binary download fully in memory at the transport layer
			// before the caller read a byte. The composers read the body under the send's token.
			HttpResponseMessage response = await httpClient
				.SendAsync(
					restRequest.HttpRequestMessage,
					HttpCompletionOption.ResponseHeadersRead,
					timeoutCts.Token)
				.ConfigureAwait(false);

			bool disposeResponse = true;
			try
			{
				// A body its composer reads whole (text, JSON result, failure) is buffered here, once, within
				// HttpClient.MaxResponseContentBufferSize, as ResponseContentRead does; a transport failure while reading
				// it is an HttpRequestException of the send (502/503). A stream or a binary success body is not buffered:
				// the caller reads it from the network.
				bool buffered = !isStreaming && (!response.IsSuccessStatusCode || !RestResponses.HasBinaryContent(response));
				if (buffered)
				{
					await response.Content
						.LoadIntoBufferAsync(httpClient.MaxResponseContentBufferSize, timeoutCts.Token)
						.ConfigureAwait(false);
				}
				else if (response.IsSuccessStatusCode && _options.ReadIdleTimeout != Timeout.InfiniteTimeSpan)
				{
					// A success read by the caller after this method returns (a stream, a binary download): a read that
					// waits longer than ReadIdleTimeout for data fails, rather than hanging on a server that stopped
					// sending. A streamed failure is read here, within Timeout, and is not wrapped.
					response.Content = new RestIdleTimeoutContent(response.Content, _options.ReadIdleTimeout, _timeProvider);
				}

				// Logged before composing, from the buffered body the composer then reads in full. Never for a
				// streaming or binary response: reading it would consume the stream the caller is about to read.
				if (logResponseBody && buffered
					&& await ReadBodyForLoggingAsync(response.Content, logging.MaxLoggedBodyLength, timeoutCts.Token)
						.ConfigureAwait(false) is { } responseBody)
				{
					LogResponseBody(_logger, logLevel, request.Name, responseBody);
				}

				RestResponseContext responseContext = new()
				{
					Message = response,
					Request = sendRequest,
					Options = _options,
					Services = _serviceProvider
				};

				RestResponse restResponse = await responseBuilder
					.CreateResponseAsync(responseContext, timeoutCts.Token)
					.ConfigureAwait(false);

				LogReceivedResponse(_logger, logLevel, restResponse.Result.StatusCode, request.Name);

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
		catch (OperationCanceledException exception)
			when (!cancellationToken.IsCancellationRequested
				&& (timeoutCts is { IsCancellationRequested: true } || exception.InnerException is TimeoutException))
		{
			// A timeout of the whole send, not the caller's cancellation: RestClientOptions.Timeout, or a timeout of the HTTP
			// stack (HttpClient.Timeout, a handler's ConnectTimeout), which throws a cancellation wrapping a TimeoutException
			// (its message names it).
			TimeoutException timeout;
			if (timeoutCts is { IsCancellationRequested: true })
			{
				LogRequestTimeout(_logger, request.Name, _options.Timeout);
				timeout = new TimeoutException($"Request timed out after {_options.Timeout}.");
			}
			else
			{
				LogRequestTimedOut(_logger, exception, request.Name);
				timeout = new TimeoutException(exception.Message, exception);
			}

			return new RestResponse
			{
				Version = httpClient.DefaultRequestVersion,
				Result = Result.Failure(HttpStatusCode.RequestTimeout).WithException(timeout),
			};
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			// The caller cancelled: that is theirs to handle, not a failed response.
			throw;
		}
		catch (Exception exception) when (!IsProgrammingError(exception, composing))
		{
			// Not caught: a programming error, to fix rather than an HTTP status to handle (see IsProgrammingError),
			// and the caller's cancellation (above).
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
	/// A transport failure is not reported as <c>500 Internal Server Error</c>, as if the server had
	/// answered. It is mapped from <see cref="HttpRequestException.HttpRequestError"/>: the server could not
	/// be reached (name resolution, connection, TLS, proxy tunnel) → <c>503 Service Unavailable</c>; it was
	/// reached but the exchange failed → <c>502 Bad Gateway</c>. An exception that carries a status code
	/// (<c>EnsureSuccessStatusCode</c>) keeps it. A per-attempt timeout of the resilience pipeline → <c>504</c>; an
	/// open circuit → <c>503</c>: neither is an answer from the server. A <see cref="TimeoutException"/> raised on the
	/// client → <c>408</c>: the <c>504</c> of System.Net is the server side of an upstream timeout.
	/// </remarks>
	private static HttpStatusCode GetFailureStatusCode(Exception exception) => exception switch
	{
		HttpRequestException { StatusCode: { } statusCode } => statusCode,
		HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError
			or HttpRequestError.ConnectionError
			or HttpRequestError.SecureConnectionError
			or HttpRequestError.ProxyTunnelError } => HttpStatusCode.ServiceUnavailable,
		HttpRequestException => HttpStatusCode.BadGateway,
		Polly.Timeout.TimeoutRejectedException => HttpStatusCode.GatewayTimeout,
		Polly.CircuitBreaker.BrokenCircuitException => HttpStatusCode.ServiceUnavailable,
		TimeoutException => HttpStatusCode.RequestTimeout,
		_ => exception.GetHttpStatusCode()
	};

	/// <summary>Whether <paramref name="exception"/> is a programming error, thrown to the caller rather than returned
	/// as a failure: a configuration error or a null argument anywhere, and an <see cref="ArgumentException"/> or
	/// <see cref="InvalidOperationException"/> raised while the request is <paramref name="composing"/>. A provider
	/// disposed under the client (<see cref="ObjectDisposedException"/>) is not: the client outlived its scope, and
	/// gets a failure.</summary>
	private static bool IsProgrammingError(Exception exception, bool composing) =>
		exception is ArgumentNullException or RestConfigurationException
		|| (composing && exception is ArgumentException or (InvalidOperationException and not ObjectDisposedException));

	/// <summary>The URI as logged: up to its path (no query, no fragment) unless
	/// <paramref name="withQuery"/>.</summary>
	private static string? LoggedUri(Uri? uri, bool withQuery)
	{
		if (uri is null)
		{
			return null;
		}

		string text = uri.OriginalString;
		int end = withQuery ? -1 : text.AsSpan().IndexOfAny('?', '#');
		return end < 0 ? text : text[..end];
	}

	/// <summary>
	/// Reads a body for logging, truncated to <see cref="RestLoggingOptions.MaxLoggedBodyLength"/>.
	/// </summary>
	/// <remarks>Reads at most <paramref name="maxLength"/> + 1 characters of a seekable (buffered) body and rewinds it,
	/// so the body is still sent or composed in full. Returns null when the body cannot be rewound or read. Callers must
	/// not use this for a streaming response: reading the body would consume the stream the caller is about to
	/// enumerate.</remarks>
	private static async Task<string?> ReadBodyForLoggingAsync(
		HttpContent content,
		int maxLength,
		CancellationToken cancellationToken)
	{
		try
		{
			Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
			if (!stream.CanSeek)
			{
				return null;
			}

			long start = stream.Position;
			char[] buffer = ArrayPool<char>.Shared.Rent(maxLength + 1);
			try
			{
				using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1024, leaveOpen: true);
				int read = await reader.ReadBlockAsync(buffer.AsMemory(0, maxLength + 1), cancellationToken).ConfigureAwait(false);
				return read <= maxLength
					? new string(buffer, 0, read)
					: string.Concat(buffer.AsSpan(0, maxLength), "…[truncated]");
			}
			finally
			{
				ArrayPool<char>.Shared.Return(buffer);
				stream.Position = start;
			}
		}
#pragma warning disable CA1031 // Diagnostics must never break the request they describe.
		catch (Exception)
#pragma warning restore CA1031
		{
			return null;
		}
	}

	[LoggerMessage(EventId = 1, Message = "Sending {Method} request to {Uri} for {RequestName}")]
	private static partial void LogSendingRequest(ILogger logger, LogLevel level, HttpMethod method, string? uri, string requestName);

	[LoggerMessage(EventId = 2, Message = "Received {StatusCode} response for {RequestName}")]
	private static partial void LogReceivedResponse(ILogger logger, LogLevel level, HttpStatusCode statusCode, string requestName);

	[LoggerMessage(EventId = 6, Message = "Request body for {RequestName}: {Body}")]
	private static partial void LogRequestBody(ILogger logger, LogLevel level, string requestName, string body);

	[LoggerMessage(EventId = 7, Message = "Response body for {RequestName}: {Body}")]
	private static partial void LogResponseBody(ILogger logger, LogLevel level, string requestName, string body);

	[LoggerMessage(EventId = 4, Level = LogLevel.Warning, Message = "Request {RequestName} timed out after {Timeout}")]
	private static partial void LogRequestTimeout(ILogger logger, string requestName, TimeSpan timeout);

	[LoggerMessage(EventId = 9, Level = LogLevel.Warning, Message = "Request {RequestName} timed out in the HTTP stack")]
	private static partial void LogRequestTimedOut(ILogger logger, Exception exception, string requestName);

	[LoggerMessage(EventId = 8, Level = LogLevel.Debug, Message = "Request {RequestName} was answered by a request interceptor")]
	private static partial void LogRequestShortCircuited(ILogger logger, string requestName);

	[LoggerMessage(EventId = 5, Level = LogLevel.Error, Message = "Request {RequestName} failed with exception")]
	private static partial void LogRequestFailed(ILogger logger, Exception exception, string requestName);
}
