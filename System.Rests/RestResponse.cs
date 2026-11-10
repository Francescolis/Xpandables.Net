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
using System.ComponentModel;
using System.Net.Http.Headers;
using System.Results;

namespace System.Rests;

/// <summary>
/// Provides the abstract base class of <see cref="RestResponse"/> and <see cref="RestResponse{TValue}"/>: the HTTP
/// version and reason phrase, and the resources the response owns.
/// </summary>
/// <remarks>The outcome (status code, headers, value, exception) is the <c>Result</c> of the derived types. A
/// response can own the HTTP response behind it (a streaming or binary response) and releases it when disposed,
/// unless it handed it to a converted response.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class Response : Disposable
{
	private List<IDisposable>? _ownedResources;
	private int _relinquished;

	/// <summary>
	/// Transfers ownership of a resource whose lifetime must match this response's.
	/// </summary>
	/// <remarks>
	/// A streaming response hands the caller a lazy sequence that reads from the live content stream, so the
	/// underlying <see cref="Net.Http.HttpResponseMessage"/> and its timeout source cannot be released when the
	/// send method returns. They cannot travel with the lazy sequence either, since
	/// <see cref="Collections.Generic.IAsyncEnumerable{T}"/> is not disposable: the response owns them and releases
	/// them when it is disposed.
	/// </remarks>
	/// <param name="resource">The resource to dispose when this response is disposed.</param>
	internal void TakeOwnershipOf(IDisposable resource)
	{
		ArgumentNullException.ThrowIfNull(resource);
		(_ownedResources ??= []).Add(resource);
	}

	/// <summary>
	/// Determines whether <paramref name="resource"/> has been handed to this response.
	/// </summary>
	internal bool Owns(IDisposable resource) => _ownedResources?.Contains(resource) == true;

	/// <summary>
	/// Gets whether this response handed its result value to a converted response, and so must not dispose it itself.
	/// </summary>
	protected bool IsRelinquished => Volatile.Read(ref _relinquished) != 0;

	/// <summary>
	/// Moves what this response owns — its resources and, through <see cref="IsRelinquished"/>, its result value when
	/// <paramref name="valueMoves"/> — to <paramref name="target"/>, the converted response that now represents the
	/// exchange.
	/// </summary>
	/// <remarks>
	/// Ownership moves to the converted response: disposing it releases the resources (a streaming conversion
	/// closes its connection), and disposing both responses never disposes the result value twice. A value the
	/// conversion does not carry (it is not of the converted type) stays with this response, which disposes it.
	/// </remarks>
	/// <returns><paramref name="target"/>.</returns>
	private protected TResponse TransferOwnershipTo<TResponse>(TResponse target, bool valueMoves = true)
		where TResponse : Response
	{
		ObjectDisposedException.ThrowIf(IsDisposed, this);

		if (valueMoves)
		{
			Volatile.Write(ref _relinquished, 1);
		}

		if (_ownedResources is { Count: > 0 } owned)
		{
			foreach (IDisposable resource in owned)
			{
				target.TakeOwnershipOf(resource);
			}

			owned.Clear();
		}

		return target;
	}

	/// <inheritdoc/>
	protected override void Dispose(bool disposing)
	{
		if (disposing && _ownedResources is not null)
		{
			// Reverse order: resources are taken outermost-first.
			for (int i = _ownedResources.Count - 1; i >= 0; i--)
			{
				_ownedResources[i].Dispose();
			}

			_ownedResources.Clear();
		}

		base.Dispose(disposing);
	}

	/// <summary>
	/// Represents the HTTP version of the response (the client's default request version for a failure raised by the
	/// client). It is a required property that can only be set during initialization.
	/// </summary>
	public required Version Version { get; init; }

	/// <summary>
	/// Represents the reason phrase associated with the HTTP response. It provides additional context about the
	/// response status.
	/// </summary>
	public string? ReasonPhrase { get; init; }

	/// <summary>
	/// Gets every header of the HTTP response, as received; <see langword="null"/> for a failure the client raised
	/// (nothing was received).
	/// </summary>
	/// <remarks>The live header collection of the received message, still readable after the response is disposed; the
	/// content headers are not included (they are on the content). The result's headers hold only those meant to travel with it
	/// (<see cref="RestClientOptions.ForwardedResponseHeaders"/>).</remarks>
	public HttpResponseHeaders? Headers { get; init; }

	/// <summary>
	/// Indicates whether the response is generic (i.e., not tied to a specific type).
	/// </summary>
	public virtual bool IsGeneric => false;
}


/// <summary>
/// Represents a non-generic response from a RESTful operation, containing status information, headers, and optional
/// error details.
/// </summary>
/// <remarks>Use this type when the response does not include a strongly-typed result value. To convert to a
/// generic response type, use the provided conversion methods or implicit operator. This class provides properties to
/// inspect the outcome of the REST operation, including success or failure status and any associated
/// exception.</remarks>
public sealed class RestResponse : Response
{
	/// <summary>
	/// Gets the outcome of the REST operation — the status code, headers and any error detail.
	/// </summary>
	public required Result Result { get; init; }

	/// <inheritdoc/>
	public sealed override bool IsGeneric => false;

	/// <summary>
	/// Converts a non-generic RestResponse instance to a generic <see cref="RestResponse{TResult}"/> instance.
	/// </summary>
	/// <remarks>This implicit conversion allows seamless use of RestResponse where a <see cref="RestResponse{TResult}"/> is
	/// expected. The content and status information from the original response are preserved in the resulting generic
	/// instance.</remarks>
	/// <param name="response">The RestResponse instance to convert. Cannot be null.</param>
	public static implicit operator RestResponse<object>(RestResponse response)
	{
		ArgumentNullException.ThrowIfNull(response);
		return response.ToRestResponse();
	}

	/// <summary>
	/// Creates a new <see cref="RestResponse{TResult}"/> instance that represents the current response state.
	/// </summary>
	/// <remarks>The converted response takes over what this one owns — the result value when it is a
	/// <typeparamref name="TResult"/> (or <see langword="null"/>) and, for a streaming response, the HTTP response behind
	/// it. A result that is already a <see cref="Result{TValue}"/> of <typeparamref name="TResult"/> (the result of a
	/// request declaring that type) is the converted response's result itself: both responses hold the same instance;
	/// any other result is copied. Dispose the converted response. A value that is not a <typeparamref name="TResult"/> is
	/// not carried over (the converted result holds <see langword="default"/>): it stays with this response, which
	/// disposes it when disposed.</remarks>
	/// <returns>A <see cref="RestResponse{TResult}"/> containing the status code, headers, result, exception, version, and reason
	/// phrase from the current response.</returns>
	public RestResponse<TResult> ToRestResponse<TResult>() =>
	   TransferOwnershipTo(
		   new RestResponse<TResult>
		   {
			   // The composed result when it has the type already (a request declaring TResult): no copy.
			   Result = Result as Result<TResult> ?? Result.ToResult<TResult>(),
			   Version = Version,
			   ReasonPhrase = ReasonPhrase,
			   Headers = Headers
		   },
		   valueMoves: Result.GetObjectValue() is null or TResult);

	/// <summary>
	/// Creates a new <see cref="RestResponse{Object}"/> instance that represents the current response state.
	/// </summary>
	/// <remarks>The converted response takes over what this one owns — the result value and, for a streaming
	/// response, the HTTP response behind it. Dispose the converted response; this one then releases
	/// nothing.</remarks>
	/// <returns>A <see cref="RestResponse{Object}"/> containing the status code, headers, result, exception, version, and reason
	/// phrase from the current response.</returns>
	public RestResponse<object> ToRestResponse() =>
	   TransferOwnershipTo(new RestResponse<object>
	   {
		   Result = Result,
		   Version = Version,
		   ReasonPhrase = ReasonPhrase,
		   Headers = Headers
	   });

	/// <inheritdoc/>
	protected override void Dispose(bool disposing)
	{
		if (IsDisposed)
		{
			return;
		}

		if (disposing && !IsRelinquished)
		{
			(Result.GetObjectValue() as IDisposable)?.Dispose();
		}

		base.Dispose(disposing);
	}

}

/// <summary>
/// Represents a REST response that contains a strongly typed result value and associated response metadata.
/// </summary>
/// <remarks>Use this class to work with REST responses where the result is expected to be of a specific type. The
/// generic parameter enables type-safe access to the response content, while also providing access to status code,
/// headers, exceptions, and other response details. This class is typically used in scenarios where deserialization of
/// the response body to a specific type is required.</remarks>
/// <typeparam name="TValue">The type of the result value returned by the REST response.</typeparam>
public sealed class RestResponse<TValue> : Response
{
	/// <inheritdoc/>
	public sealed override bool IsGeneric => true;

	/// <summary>
	/// Gets the outcome of the REST operation — the status code, headers, error detail and the typed value.
	/// Allows setting the result during initialization.
	/// </summary>
	public required Result<TValue> Result { get; init; }

	/// <summary>
	/// Converts the current object into a RestResponse instance with its properties populated.
	/// </summary>
	/// <param name="response">The response to be converted.</param>
	public static implicit operator RestResponse(RestResponse<TValue> response)
	{
		ArgumentNullException.ThrowIfNull(response);
		return response.ToRestResponse();
	}

	/// <summary>
	/// Converts a <see cref="RestResponse"/> to a <see cref="RestResponse{TValue}"/>.
	/// </summary>
	/// <param name="response">The response to convert.</param>
	public static implicit operator RestResponse<TValue>(RestResponse response)
	{
		ArgumentNullException.ThrowIfNull(response);
		return response.ToRestResponse<TValue>();
	}

	/// <summary>
	/// Converts this generic response to a non-generic <see cref="RestResponse"/>.
	/// </summary>
	/// <remarks>The converted response takes over what this one owns — the result value and, for a streaming
	/// response, the HTTP response behind it. Dispose the converted response; this one then releases
	/// nothing.</remarks>
	/// <returns>A <see cref="RestResponse"/> containing the status code, headers, exception, version, and reason phrase
	/// from the original response.</returns>
	public RestResponse ToRestResponse() =>
		TransferOwnershipTo(new RestResponse
		{
			Result = Result,
			Version = Version,
			ReasonPhrase = ReasonPhrase,
			Headers = Headers
		});

	/// <inheritdoc/>
	protected override void Dispose(bool disposing)
	{
		if (IsDisposed)
		{
			return;
		}

		if (disposing && !IsRelinquished)
		{
			(Result.Value as IDisposable)?.Dispose();
		}

		base.Dispose(disposing);
	}

}
