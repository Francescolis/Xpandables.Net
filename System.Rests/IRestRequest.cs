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
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Results;

namespace System.Rests;

/// <summary>
/// Defines a contract for RESTful requests. 
/// It serves as a blueprint for implementing REST request functionalities.
/// </summary>
public interface IRestRequest
{
	/// <summary>
	/// Returns the name of the type of the current instance as a string.
	/// This is typically the class name.
	/// </summary>
	/// <remarks>It names the request in the log entries of <see cref="RestClient"/>. A public <c>string Name</c>
	/// property declared by the request (a record parameter <c>Name</c>, for example) implements this member, and its
	/// value is then what the logs show.</remarks>
	string Name => GetType().Name;

	/// <summary>
	/// Returns the default value of the ResultType, which can be null. 
	/// It indicates the type of the result.
	/// </summary>
	Type? ResultType => default;
}

/// <summary>
/// Represents the result of a REST request operation.
/// </summary>
/// <remarks>This interface extends <see cref="IRestRequest"/>, providing additional context or result information for REST request processing.</remarks>
public interface IRestRequestResult : IRestRequest
{
	/// <summary>
	/// Gets the type of the result produced by the REST request.
	/// </summary>
	new Type ResultType { get; }

	[NotNull]
	[EditorBrowsable(EditorBrowsableState.Never)]
	Type? IRestRequest.ResultType => ResultType;

	/// <summary>The success result of a deserialized value, typed by <see cref="IRestRequestResult{TResult}"/>.</summary>
	internal Result ToSuccess(object? value, HttpStatusCode statusCode) => Result.Success(value, statusCode);
}

/// <summary>
/// Defines the result of a REST request that returns a strongly typed value.
/// </summary>
/// <typeparam name="TResult">The type of the result returned by the REST request. Must be a non-nullable type.</typeparam>
public interface IRestRequestResult<TResult> : IRestRequestResult
	where TResult : notnull
{
	/// <summary>
	/// Returns the default value of the ResultType, which can be null. 
	/// It indicates the type of the result.
	/// </summary>
	new Type ResultType => typeof(TResult);

	[EditorBrowsable(EditorBrowsableState.Never)]
	Type IRestRequestResult.ResultType => ResultType;

	/// <summary>A <see cref="Result{TValue}"/> of <typeparamref name="TResult"/>: the typed response is this result, not a
	/// copy. A value of another type (a <see cref="ResultType"/> declared otherwise) is kept, as an object.</summary>
	/// <remarks>A type implementing this interface for two result types has no single implementation of this member and
	/// does not compile: a request has one result type.</remarks>
	[SuppressMessage("Design", "CA1033:Interface methods should be callable by child types",
		Justification = "An internal member of the library, called by its result composer; implementers have nothing to call.")]
	Result IRestRequestResult.ToSuccess(object? value, HttpStatusCode statusCode)
	{
		// Statements, not a conditional or switch expression: a Result<T> converts implicitly from any value, which would
		// make the expression's type Result<object> and wrap the typed result as its value.
		if (value is TResult typed)
		{
			return Result.Success(typed, statusCode);
		}

		if (value is null)
		{
			return Result.Success<TResult>(default, statusCode);
		}

		return Result.Success(value, statusCode);
	}
}

/// <summary>
/// Represents a REST request whose response is a JSON array read element by element as the body arrives
/// (an <see cref="IAsyncEnumerable{T}"/>).
/// </summary>
/// <remarks>The response body is not buffered: the response owns the HTTP response and its connection until it is
/// disposed. For a request body sent as a stream, see <see cref="IRestStream"/>.</remarks>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "A request whose response is streamed; the name describes the request, not a Stream subtype.")]
public interface IRestRequestStream : IRestRequest
{
	/// <summary>
	/// Gets the type of the result produced by the REST request.
	/// </summary>
	new Type ResultType { get; }

	[NotNull]
	[EditorBrowsable(EditorBrowsableState.Never)]
	Type? IRestRequest.ResultType => ResultType;
}

/// <summary>
/// Represents a strongly typed REST request stream that produces results of a specified type.
/// </summary>
/// <typeparam name="TResult">The type of the result produced by the request stream. Must be a non-nullable type.</typeparam>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "A request whose response is streamed; the name describes the request, not a Stream subtype.")]
public interface IRestRequestStream<TResult> : IRestRequestStream
	where TResult : notnull
{
	/// <summary>
	/// Returns the default value of the ResultType, which can be null. 
	/// It indicates the type of the result.
	/// </summary>
	new Type ResultType => typeof(TResult);

	[EditorBrowsable(EditorBrowsableState.Never)]
	Type IRestRequestStream.ResultType => ResultType;
}


/// <summary>
/// Represents a REST request that supports retrieving paged results as a stream.
/// </summary>
/// <remarks>This interface extends <see cref="IRestRequest"/> to provide support for paged streaming scenarios, such as iterating over large result sets
/// that are returned in multiple pages from a REST API.</remarks>
public interface IRestRequestStreamPaged : IRestRequest
{
	/// <summary>
	/// Gets the type of the result produced by the REST request.
	/// </summary>
	new Type ResultType { get; }

	[NotNull]
	[EditorBrowsable(EditorBrowsableState.Never)]
	Type? IRestRequest.ResultType => ResultType;
}

/// <summary>
/// Defines a strongly typed, paged streaming REST request that returns results of a specified type.
/// </summary>
/// <typeparam name="TResult">The type of the result returned by the request. Must not be null.</typeparam>
public interface IRestRequestStreamPaged<TResult> : IRestRequestStreamPaged
	where TResult : notnull
{
	/// <summary>
	/// Returns the type of the result for this paged stream request.
	/// </summary>
	new Type ResultType => typeof(TResult);

	[EditorBrowsable(EditorBrowsableState.Never)]
	Type IRestRequestStreamPaged.ResultType => ResultType;
}

