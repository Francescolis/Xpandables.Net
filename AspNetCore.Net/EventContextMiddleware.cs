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
using System.Diagnostics;
using System.Globalization;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Microsoft.AspNetCore;

/// <summary>
/// Middleware that manages the event context for each HTTP request, setting correlation and causation identifiers for
/// distributed tracing and event tracking.
/// </summary>
/// <remarks>EventContextMiddleware reads the correlation id from its header, else the trace id of the current
/// W3C activity (32 hex digits; another id format is not used), else a new identifier (a GUID, 32 hex digits), and
/// the causation id from its header, and makes them available via ICorrelationContextAccessor for the duration of the
/// request. It also ensures the correlation ID is always included in the response headers, set again when the response
/// starts, so an error response written after a <c>Response.Clear()</c> (the exception handler's) carries it too. This
/// middleware is typically used to enable end-to-end tracing and event correlation across distributed systems. Register this
/// middleware early in the pipeline to ensure downstream components have access to the event context. Identifiers
/// longer than 100 characters (the width of the event tables' columns) or with characters outside visible ASCII are
/// ignored: the correlation falls back to the W3C activity's trace id or a new identifier. The trace context
/// (<c>traceparent</c>) is never a correlation identifier.</remarks>
public sealed class EventContextMiddleware : IMiddleware
{
	/// <summary>The width of the event tables' <c>CorrelationId</c> and <c>CausationId</c> columns (Xpandables.Events).</summary>
	private const int MaxIdentifierLength = 100;

	private readonly ICorrelationContextAccessor _contextAccessor;
	private readonly IOptionsMonitor<EventContextOptions> _options;

	/// <summary>
	/// Initializes a new instance of the EventContextMiddleware class with the specified event context accessor and
	/// options.
	/// </summary>
	/// <param name="contextAccessor">The accessor used to retrieve and manage the current event context.</param>
	/// <param name="options">The options monitor; its current value is read on each request.</param>
	/// <exception cref="ArgumentNullException">Thrown if contextAccessor or options is null.</exception>
	public EventContextMiddleware(
		ICorrelationContextAccessor contextAccessor,
		IOptionsMonitor<EventContextOptions> options)
	{
		_contextAccessor = contextAccessor ?? throw new ArgumentNullException(nameof(contextAccessor));
		_options = options ?? throw new ArgumentNullException(nameof(options));
	}

	/// <inheritdoc/>
	public async Task InvokeAsync(HttpContext context, RequestDelegate next)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(next);

		// Read per request rather than subscribed to: a change applies from the next request, and a custom middleware
		// registered transient makes no subscription per request.
		EventContextOptions options = _options.CurrentValue;

		// The correlation header, else the trace id of the current activity, else a new identifier: never the trace context.
		string correlationValue =
			Identifier(ReadHeaderValue(context, options.CorrelationIdHeaderName))
			?? (Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity
				? activity.TraceId.ToHexString()
				: Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));

		string? causationValue = Identifier(ReadHeaderValue(context, options.CausationIdHeaderName));

		var eventContext = new CorrelationContext
		{
			CorrelationId = correlationValue,
			CausationId = causationValue
		};

		using IDisposable _ = _contextAccessor.BeginScope(eventContext);

		context.Response.Headers[options.CorrelationIdHeaderName] = correlationValue;
		context.Response.OnStarting(
			static state =>
			{
				(HttpResponse response, string name, string value) = ((HttpResponse, string, string))state;
				response.Headers[name] = value;
				return Task.CompletedTask;
			},
			(context.Response, options.CorrelationIdHeaderName, correlationValue));

		await next(context).ConfigureAwait(false);
	}

	private static string? ReadHeaderValue(HttpContext httpContext, string headerName) =>
		httpContext.Request.Headers.TryGetValue(headerName, out StringValues values) && values.Count > 0 ? values[0] : null;

	/// <summary>
	/// <paramref name="value"/> when the event tables can hold it — 1 to 100 visible ASCII characters — otherwise
	/// <see langword="null"/>: a longer header would fail every event append, so it is neither used nor echoed back.
	/// </summary>
	private static string? Identifier(string? value) =>
		value is { Length: > 0 and <= MaxIdentifierLength } && !value.AsSpan().ContainsAnyExceptInRange('!', '~')
			? value
			: null;
}
