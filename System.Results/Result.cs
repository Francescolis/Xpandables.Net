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
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text.Json.Serialization;

namespace System.Results;

/// <summary>
/// Represents the outcome of an operation, including HTTP status code, error details, headers, and optional metadata.
/// </summary>
public partial class Result : Disposable
{
	/// <summary>
	/// Indicates whether the operation was successful based on the HTTP status code.
	/// </summary>
	public bool IsSuccess => StatusCode.IsSuccess;

	/// <summary>
	/// Indicates whether the operation represents an informational response based on the HTTP status code.
	/// </summary>
	public bool IsInformational => StatusCode.IsInformational;

	/// <summary>
	/// Indicates whether the operation failed based on the HTTP status code.
	/// </summary>
	public bool IsFailure => StatusCode.IsFailure;

	/// <summary>
	/// Represents the HTTP status code associated with the operation result.
	/// </summary>
	public HttpStatusCode StatusCode
	{
		get;
		internal set => field = value;
	} = HttpStatusCode.OK;

	/// <summary>
	/// Represents a short, human-readable summary of the problem type.
	/// </summary>
	public string? Title { get; internal set; }

	/// <summary>
	/// Represents a detailed, human-readable explanation specific to this occurrence of the problem.
	/// </summary>
	public string? Detail { get; internal set; }

	/// <summary>
	/// Represents a URI reference that identifies a resource relevant to the operation result.
	/// </summary>
	public Uri? Location { get; internal set; }

	[EditorBrowsable(EditorBrowsableState.Never)]
	internal object? Value { get; set; }

	/// <summary>
	/// Represents a collection of errors associated with the operation result.
	/// </summary>
	public ElementCollection Errors { get; init; } = [];

	/// <summary>
	/// Represents a collection of headers associated with the operation result.
	/// The headers can include additional metadata relevant to the operation context.
	/// </summary>
	public ElementCollection Headers { get; internal set; } = [];

	/// <summary>
	/// Represents a collection of extensions associated with the operation result.
	/// </summary>
	public ElementCollection Extensions { get; internal set; } = [];

	/// <summary>
	/// Gets the current value held by the instance.
	/// </summary>
	/// <returns>The value associated with the instance, or null if no value is set.</returns>
	[SuppressMessage("Design", "CA1024:Use properties where appropriate", Justification = "<Pending>")]
	public object? GetObjectValue() => Value;

	/// <summary>
	/// Represents an exception associated with the operation result, if any.
	/// </summary>
	[JsonIgnore]
	public Exception? Exception { get; internal set; }

	/// <summary>
	/// Creates a Result that combines the details of the current instance with those of the specified
	/// Result.
	/// </summary>
	/// <remarks>If the specified Result provides non-empty Title or Detail values, they replace those in the
	/// current instance. Errors, headers, extensions, and exception information from the specified Result are
	/// combined with those of the current instance.</remarks>
	/// <param name="other">The Result whose properties and error information are merged into the current instance. Cannot be null.</param>
	/// <returns>A Result containing merged titles, details, errors, headers, extensions, and exception information from
	/// both instances.</returns>
	public Result Merge(Result other)
	{
		ArgumentNullException.ThrowIfNull(other);

		if (!string.IsNullOrEmpty(other.Title))
		{
			this.WithTitle(other.Title);
		}
		if (!string.IsNullOrEmpty(other.Detail))
		{
			this.WithDetail(other.Detail);
		}

		this.WithErrors(other.Errors);
		this.WithHeaders(other.Headers);
		this.WithExtensions(other.Extensions);
		if (other.Exception is not null)
		{
			this.WithException(other.Exception);
		}

		return this;
	}

	/// <summary>
	/// Converts the current result to a Result with the specified value.
	/// </summary>
	/// <typeparam name="TValue">The type of the value to include in the result.</typeparam>
	/// <param name="value">The value to include in the result.</param>
	/// <returns>A Result containing the specified value and copied properties from the current instance.</returns>
	public Result<TValue> ToResult<TValue>(TValue? value = default)
	{
		return new Result<TValue>
		{
			StatusCode = StatusCode,
			Title = Title,
			Detail = Detail,
			Location = Location,
			Headers = Headers,
			Errors = Errors,
			Exception = Exception,
			Extensions = Extensions,
			Value = value ?? (Value is TValue val ? val : default)
		}
		;
	}

	/// <summary>
	/// Creates a new ResultException that represents the current result.
	/// </summary>
	/// <returns>An ResultException initialized with the current result.</returns>
	public ResultException ToResultException() => new(this);

	/// <inheritdoc/>
	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			if (Value is IDisposable disposableValue)
			{
				disposableValue.Dispose();
			}
		}

		base.Dispose(disposing);
	}
}

/// <summary>
/// Represents a result with a strongly-typed value.
/// </summary>
/// <typeparam name="TValue">The type of the result value.</typeparam>
public class Result<TValue> : Result
{
	/// <summary>
	/// Gets or sets the value of the result.
	/// </summary>
	[MaybeNull, AllowNull]
	public new TValue Value
	{
		get => base.Value is TValue value ? value : default;
		init => base.Value = value;
	}
}

/// <summary>
/// Provides extension methods for creating modified copies of Result instances with updated properties or
/// collections.
/// </summary>
/// <remarks>These methods enable a fluent approach to updating Result instances by returning objects
/// with the specified changes applied. The original instance is never modified. This class is intended to simplify the
/// process of customizing Result objects in a safe and immutable manner.</remarks>
public static partial class ResultExtensions
{
	/// <summary>
	/// Creates a Result instance with the specified HTTP status code.
	/// </summary>
	/// <param name="this">The Result instance to update. Cannot be null.</param>
	/// <param name="statusCode">The HTTP status code to assign to the returned Result.</param>
	/// <returns>A Result instance with the specified status code. The original instance is not modified.</returns>
	public static Result WithStatusCode(this Result @this, HttpStatusCode statusCode)
	{
		ArgumentNullException.ThrowIfNull(@this);
		@this.StatusCode = statusCode;
		return @this;
	}

	/// <summary>
	/// Returns a Result instance with the specified title set.
	/// </summary>
	/// <remarks>This method does not modify the original instance. Instead, it returns a instance with the
	/// updated title.</remarks>
	/// <param name="this">The Result instance to copy and update. Cannot be null.</param>
	/// <param name="title">The title to assign to the Result instance. Cannot be null.</param>
	/// <returns>A Result instance with the Title property set to the specified value.</returns>
	public static Result WithTitle(this Result @this, string title)
	{
		ArgumentNullException.ThrowIfNull(@this);
		ArgumentNullException.ThrowIfNull(title);

		@this.Title = title;

		return @this;
	}

	/// <summary>
	/// Creates a copy of the current Result with the specified detail message.
	/// </summary>
	/// <remarks>This method does not modify the original instance. It returns a object with the updated
	/// detail.</remarks>
	/// <param name="this">The Result instance to copy.</param>
	/// <param name="detail">The detail message to associate with the result. Cannot be null.</param>
	/// <returns>A Result instance with the Detail property set to the specified value.</returns>
	public static Result WithDetail(this Result @this, string detail)
	{
		ArgumentNullException.ThrowIfNull(@this);
		ArgumentNullException.ThrowIfNull(detail);

		@this.Detail = detail;
		return @this;
	}

	/// <summary>
	/// Returns a Result instance with the specified location set.
	/// </summary>
	/// <remarks>This method does not modify the original instance; it returns a instance with the updated
	/// Location property.</remarks>
	/// <param name="this">The Result instance to copy and update. Cannot be null.</param>
	/// <param name="location">The URI to assign to the Location property. Cannot be null.</param>
	/// <returns>A Result instance with the Location property set to the specified URI.</returns>
	public static Result WithLocation(this Result @this, Uri location)
	{
		ArgumentNullException.ThrowIfNull(@this);
		ArgumentNullException.ThrowIfNull(location);

		@this.Location = location;
		return @this;
	}

	/// <summary>
	/// Returns a Result with the specified value.
	/// </summary>
	/// <param name="this">The Result instance.</param>
	/// <param name="value">The value to set.</param>
	/// <returns>A Result with the specified value.</returns>
	public static Result WithValue(this Result @this, object value)
	{
		ArgumentNullException.ThrowIfNull(@this);
		ArgumentNullException.ThrowIfNull(value);

		@this.Value = value;
		return @this;
	}

	/// <summary>
	/// Returns a Result instance with the specified header key and value added to the Headers collection.
	/// </summary>
	/// <remarks>This method does not modify the original Result instance. Instead, it returns a instance
	/// with the updated Headers collection.</remarks>
	/// <param name="this">The Result instance to which the header will be added. Cannot be null.</param>
	/// <param name="key">The name of the header to add. Cannot be null.</param>
	/// <param name="value">The value of the header to add. Cannot be null.</param>
	/// <returns>A Result instance that includes the specified header in its Headers collection.</returns>
	public static Result WithHeader(this Result @this, string key, string value)
	{
		ArgumentNullException.ThrowIfNull(@this);
		ArgumentNullException.ThrowIfNull(key);
		ArgumentNullException.ThrowIfNull(value);

		@this.Headers.Add(key, value);
		return @this;
	}

	/// <summary>
	/// Returns a Result instance with the specified headers added to the existing collection.
	/// </summary>
	/// <param name="this">The Result instance to which headers will be added.</param>
	/// <param name="headers">The collection of headers to add. Cannot be null.</param>
	/// <returns>A Result instance containing the combined headers.</returns>
	public static Result WithHeaders(this Result @this, ElementCollection headers)
	{
		ArgumentNullException.ThrowIfNull(@this);

		@this.Headers.Merge(headers);
		return @this;
	}

	/// <summary>
	/// Adds a key-value pair to the Extensions collection of the specified Result and returns a instance with
	/// the updated extensions.
	/// </summary>
	/// <remarks>This method does not modify the original Result instance. Instead, it returns a instance
	/// with the updated Extensions collection. If the specified key already exists in the Extensions collection, an
	/// exception may be thrown.</remarks>
	/// <param name="this">The Result instance to which the extension will be added. Cannot be null.</param>
	/// <param name="key">The key of the extension to add. Cannot be null.</param>
	/// <param name="value">The value of the extension to add. Cannot be null.</param>
	/// <returns>A Result instance with the specified extension added to its Extensions collection.</returns>
	public static Result WithExtension(this Result @this, string key, string value)
	{
		ArgumentNullException.ThrowIfNull(@this);
		ArgumentNullException.ThrowIfNull(key);
		ArgumentNullException.ThrowIfNull(value);

		@this.Extensions.Add(key, value);
		return @this;
	}

	/// <summary>
	/// Returns a Result instance with the specified extensions added to its existing collection.
	/// </summary>
	/// <param name="this">The Result instance to which the extensions will be added. Cannot be null.</param>
	/// <param name="extensions">The collection of extensions to add to the Result. Cannot be null.</param>
	/// <returns>A Result instance containing the combined extensions.</returns>
	public static Result WithExtensions(this Result @this, ElementCollection extensions)
	{
		ArgumentNullException.ThrowIfNull(@this);

		@this.Extensions.Merge(extensions);
		return @this;
	}

	/// <summary>
	/// Adds an error entry with the specified key and error message to the failure result.
	/// </summary>
	/// <param name="this">The failure result to which the error will be added. Cannot be null.</param>
	/// <param name="key">The key that identifies the error. Cannot be null.</param>
	/// <param name="error">The error message to associate with the specified key. Cannot be null.</param>
	/// <returns>A Result instance that includes the specified error entry.</returns>
	public static Result WithError(this Result @this, string key, string error)
	{
		ArgumentNullException.ThrowIfNull(@this);
		ArgumentNullException.ThrowIfNull(key);
		ArgumentNullException.ThrowIfNull(error);

		@this.Errors.Add(key, error);
		return @this;
	}

	/// <summary>
	/// Adds an error to the failure result.
	/// </summary>
	/// <param name="this">The failure result to add the error to.</param>
	/// <param name="error">The error to add.</param>
	/// <returns>A failure result with the added error.</returns>
	public static Result WithError(this Result @this, ElementEntry error)
	{
		ArgumentNullException.ThrowIfNull(@this);

		@this.Errors.Add(error);
		return @this;
	}

	/// <summary>
	/// Adds the specified collection of errors to the current failure result and returns a instance with the combined
	/// errors.
	/// </summary>
	/// <param name="this">The failure result to which errors will be added. Cannot be null.</param>
	/// <param name="errors">The collection of errors to add to the failure result. Cannot be null.</param>
	/// <returns>A Result instance containing the combined errors from the original result and the specified collection.</returns>
	public static Result WithErrors(this Result @this, ElementCollection errors)
	{
		ArgumentNullException.ThrowIfNull(@this);

		@this.Errors.AddRange(errors);
		return @this;
	}

	/// <summary>
	/// Creates a Result instance with the specified exception attached.
	/// </summary>
	/// <param name="this">The Result to augment with the exception. Cannot be null.</param>
	/// <param name="exception">The exception to associate with the Result. Cannot be null.</param>
	/// <returns>A Result instance that includes the specified exception.</returns>
	public static Result WithException(this Result @this, Exception exception)
	{
		ArgumentNullException.ThrowIfNull(@this);
		ArgumentNullException.ThrowIfNull(exception);

		Exception? existingException = @this.Exception;

		if (existingException is not null)
		{
			if (existingException is AggregateException aggregate)
			{
				existingException = new AggregateException(aggregate.InnerExceptions.Append(exception));
			}
			else
			{
				existingException = new AggregateException(existingException, exception);
			}
		}
		else
		{
			existingException = exception;
		}

		@this.Exception = existingException;

		return @this;
	}
}
