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
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Microsoft.AspNetCore.Http;
/// <summary>
/// Represents an HTTP result that asynchronously serializes and streams a paged enumerable of results as JSON in
/// response to a request.
/// </summary>
/// <remarks>This result is intended for use in ASP.NET Core endpoints that return large or paged datasets,
/// enabling efficient streaming of JSON data to the client. The item metadata comes from the
/// <see cref="IJsonSerializerContext"/>. The response content type, when not already set, is the one the endpoint
/// declares for the response status, otherwise "application/json; charset=utf-8". A failure before the first flush is
/// answered 500 (and rethrown for the result middleware); after it, the connection is aborted. The sequence is
/// disposed once its serialization ends, successfully or not. A context without metadata for
/// <typeparamref name="TResult"/> fails the same way: the <see cref="InvalidOperationException"/> is answered 500 and
/// rethrown, and the sequence is disposed.</remarks>
/// <typeparam name="TResult">The type of elements contained in the paged enumerable to be serialized and streamed.</typeparam>
/// <remarks>
/// Initializes a new instance of the <see cref="AsyncPagedResult{TResult}"/> class that streams
/// <paramref name="results"/> with the metadata of <paramref name="jsonSerializerContext"/>.
/// </remarks>
/// <param name="results">An asynchronous paged enumerable that supplies the sequence of result items. Cannot be null.</param>
/// <param name="jsonSerializerContext">The JSON serializer context that provides type metadata for serializing the result items. Cannot be null.</param>
/// <exception cref="ArgumentNullException">Thrown if <paramref name="results"/> or <paramref name="jsonSerializerContext"/> is null.</exception>
public sealed class AsyncPagedResult<TResult>(
	IAsyncPagedEnumerable<TResult> results,
	IJsonSerializerContext jsonSerializerContext) : IResult
{
	private readonly IAsyncPagedEnumerable<TResult> _results = ThrowIfNull(results);
	private readonly IJsonSerializerContext _jsonSerializerContext = ThrowIfNull(jsonSerializerContext);

	private static T ThrowIfNull<T>(T value, [CallerArgumentExpression(nameof(value))] string? name = null)
		where T : class
	{
		ArgumentNullException.ThrowIfNull(value, name);
		return value;
	}

	/// <inheritdoc/>
	public async Task ExecuteAsync(HttpContext httpContext)
	{
		ArgumentNullException.ThrowIfNull(httpContext);

		httpContext.Response.ContentType ??= httpContext.GetContentType("application/json; charset=utf-8");
		CancellationToken cancellationToken = httpContext.RequestAborted;
		PipeWriter pipeWriter = httpContext.Response.BodyWriter;

		try
		{
			// Resolved inside the try: a context without metadata for the result fails like the serialization, with a 500
			// and the sequence released.
			JsonTypeInfo<TResult> typeInfo = _jsonSerializerContext.ResolveJsonTypeInfo<TResult>();

			await JsonSerializer
				.SerializeAsyncPaged(pipeWriter, _results, typeInfo, cancellationToken)
				.ConfigureAwait(false);
		}
		catch (Exception)
			when (!cancellationToken.IsCancellationRequested)
		{
			// A cancellation of the request passes through untouched: the client is gone.
			if (httpContext.Response.HasStarted)
			{
				// The serializer flushes each batch, so the status and part of the page are on the wire. Ending the
				// response normally would hand the client a truncated body that looks complete: abort the connection.
				httpContext.Abort();
			}
			else
			{
				httpContext.Response.Clear();
				httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
			}

			throw;
		}
		finally
		{
			// IResult offers no disposal hook, so this is the only place the sequence can be released.
			// It commonly owns a database reader, an HTTP response, or a PipeReader over one; leaving
			// it undisposed would leak a handle per request.
			await _results.DisposeAsync().ConfigureAwait(false);
		}
	}
}
