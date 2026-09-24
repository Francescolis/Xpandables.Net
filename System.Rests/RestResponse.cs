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
using System.Results;

namespace System.Rests;

/// <summary>
/// Provides an abstract base class for HTTP response representations, encapsulating status code, headers, result data,
/// exception information, and versioning details for RESTful operations.
/// </summary>
/// <remarks>This class is intended to be inherited by concrete response types that represent the outcome of HTTP
/// requests in a RESTful context. It exposes properties for accessing the HTTP status code, headers, result payload,
/// and any exception that may have occurred during the operation. The class also includes properties to determine
/// whether the response indicates success or failure, and supports proper resource cleanup through the IDisposable
/// pattern. Instances of this class are typically created and initialized by HTTP client implementations or REST
/// frameworks.</remarks>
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
	/// send method returns. Ownership previously was documented as transferring "to the caller through the lazy
	/// enumerable", but nothing implemented that — <see cref="Collections.Generic.IAsyncEnumerable{T}"/> is not
	/// disposable — so every streaming call leaked a connection.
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
	/// Gets whether this response handed its result and resources to a converted response, and so must not
	/// dispose them itself.
	/// </summary>
	protected bool IsRelinquished => Volatile.Read(ref _relinquished) != 0;

	/// <summary>
	/// Moves everything this response owns — its resources and, through <see cref="IsRelinquished"/>, its
	/// result value — to <paramref name="target"/>, the converted response that now represents the exchange.
	/// </summary>
	/// <remarks>
	/// A conversion used to copy the result into a new response and leave the resources behind: disposing
	/// the converted response released nothing (a streaming conversion leaked its connection), and disposing
	/// both disposed the result value twice. Ownership now moves to the converted response.
	/// </remarks>
	/// <returns><paramref name="target"/>.</returns>
	private protected TResponse TransferOwnershipTo<TResponse>(TResponse target)
		where TResponse : Response
	{
		ObjectDisposedException.ThrowIf(IsDisposed, this);

		Volatile.Write(ref _relinquished, 1);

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
	/// Represents the version of an assembly or application. It is a required property that can only be set during
	/// initialization.
	/// </summary>
	public required Version Version { get; init; }

	/// <summary>
	/// Represents the reason phrase associated with the HTTP response. It provides additional context about the
	/// response status.
	/// </summary>
	public string? ReasonPhrase { get; init; }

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
	/// Represents a static, read-only instance of an empty HTTP response with a status code of NoContent (204).
	/// </summary>
	/// <remarks>Use this instance as a default response when no content is available to return. The response
	/// has an empty collection of headers and uses HTTP version 1.1.</remarks>
	public static readonly RestResponse Empty = new()
	{
		Result = Result.NoContent(),
		Version = new Version(1, 1)
	};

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
	/// <remarks>The converted response takes over what this one owns — the result value and, for a streaming
	/// response, the HTTP response behind it. Dispose the converted response; this one no longer releases
	/// anything.</remarks>
	/// <returns>A <see cref="RestResponse{TResult}"/> containing the status code, headers, result, exception, version, and reason
	/// phrase from the current response.</returns>
	public RestResponse<TResult> ToRestResponse<TResult>() =>
	   TransferOwnershipTo(new RestResponse<TResult>
	   {
		   Result = Result.ToResult<TResult>(),
		   Version = Version,
		   ReasonPhrase = ReasonPhrase
	   });

	/// <summary>
	/// Creates a new <see cref="RestResponse{Object}"/> instance that represents the current response state.
	/// </summary>
	/// <remarks>The converted response takes over what this one owns — the result value and, for a streaming
	/// response, the HTTP response behind it. Dispose the converted response; this one no longer releases
	/// anything.</remarks>
	/// <returns>A <see cref="RestResponse{Object}"/> containing the status code, headers, result, exception, version, and reason
	/// phrase from the current response.</returns>
	public RestResponse<object> ToRestResponse() =>
	   TransferOwnershipTo(new RestResponse<object>
	   {
		   Result = Result,
		   Version = Version,
		   ReasonPhrase = ReasonPhrase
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
	/// Gets the result of type TValue or returns the default value if not available. Allows setting the result during
	/// initialization.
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
	/// Converts a generic <see cref="RestResponse{TResult}"/> to a <see cref="RestResponse"/> with the specified result
	/// type.
	/// </summary>
	/// <remarks>The converted response takes over what this one owns — the result value and, for a streaming
	/// response, the HTTP response behind it. Dispose the converted response; this one no longer releases
	/// anything.</remarks>
	/// <returns>A <see cref="RestResponse"/> containing the status code, headers, exception, version, and reason phrase
	/// from the original response.</returns>
	public RestResponse ToRestResponse() =>
		TransferOwnershipTo(new RestResponse
		{
			Result = Result,
			Version = Version,
			ReasonPhrase = ReasonPhrase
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
