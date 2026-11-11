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
/// Specifies the strategy for handling duplicate entries when merging Result collections.
/// </summary>
/// <remarks>
/// <para>
/// This enumeration controls how duplicate keys in errors, headers, and extensions are handled during Result merge operations.
/// </para>
/// </remarks>
public enum MergeStrategy
{
	/// <summary>
	/// Concatenates values for duplicate keys (default behavior).
	/// Both the existing and new values are preserved, combined into a single entry, unless the new values are
	/// identical to the existing ones (the same values in the same order), which are then kept once.
	/// </summary>
	Concat = 0,

	/// <summary>
	/// Keeps the existing value for duplicate keys, discarding the new value.
	/// </summary>
	KeepExisting = 1,

	/// <summary>
	/// Replaces the existing value with the new value for duplicate keys.
	/// </summary>
	Replace = 2,

	/// <summary>
	/// Throws an exception when duplicate keys are encountered.
	/// Useful for strict validation scenarios where duplicates are not expected.
	/// </summary>
	Throw = 3
}

/// <summary>
/// Represents the outcome of an operation, including HTTP status code, error details, headers, and optional metadata.
/// </summary>
public partial class Result : IEquatable<Result>
{
	/// <summary>
	/// Indicates whether the operation was successful based on the HTTP status code.
	/// </summary>
	/// <remarks>Derived from <see cref="StatusCode"/>: not serialized.</remarks>
	[JsonIgnore]
	public bool IsSuccess => StatusCode.IsSuccess;

	/// <summary>
	/// Indicates whether the operation represents an informational response based on the HTTP status code.
	/// </summary>
	/// <remarks>Derived from <see cref="StatusCode"/>: not serialized.</remarks>
	[JsonIgnore]
	public bool IsInformational => StatusCode.IsInformational;

	/// <summary>
	/// Indicates whether the operation failed: a client error (4xx) or a server error (5xx). A redirect (3xx) is not a failure.
	/// </summary>
	/// <remarks>Derived from <see cref="StatusCode"/>: not serialized.</remarks>
	[JsonIgnore]
	public bool IsFailure => StatusCode.IsFailure;

	/// <summary>
	/// Represents the HTTP status code associated with the operation result.
	/// </summary>
	public HttpStatusCode StatusCode { get => _statusCode; init => _statusCode = value; }

	/// <summary>
	/// Represents a short, human-readable summary of the problem type.
	/// </summary>
	public string? Title { get => _title; init => _title = value; }

	/// <summary>
	/// Represents a detailed, human-readable explanation specific to this occurrence of the problem.
	/// </summary>
	public string? Detail { get => _detail; init => _detail = value; }

	/// <summary>
	/// Represents a URI reference that identifies a resource relevant to the operation result.
	/// </summary>
	public Uri? Location { get => _location; init => _location = value; }

	// Written after construction by the With* extensions; the public setters are init-only.
	internal HttpStatusCode _statusCode = HttpStatusCode.OK;
	internal string? _title;
	internal string? _detail;
	internal Uri? _location;

	[EditorBrowsable(EditorBrowsableState.Never)]
	internal object? _value;
	internal bool _isValueSet;

	[EditorBrowsable(EditorBrowsableState.Never)]
	internal object? Value
	{
		get => _value;
		set { _isValueSet = true; _value = value; }
	}

	// Created when first used, through the property: most results carry none of them. Read through the fields, a null
	// collection is an empty one, and comparing, hashing, copying or merging an empty one creates nothing.
	private ElementCollection? _errors;
	private ElementCollection? _headers;
	private ElementCollection? _extensions;

	/// <summary>
	/// Represents a collection of errors associated with the operation result.
	/// </summary>
	public ElementCollection Errors
	{
		get => LazyInitializer.EnsureInitialized(ref _errors, static () => []);
		init => _errors = value;
	}

	/// <summary>
	/// Represents a collection of headers associated with the operation result.
	/// The headers can include additional metadata relevant to the operation context.
	/// </summary>
	public ElementCollection Headers
	{
		get => LazyInitializer.EnsureInitialized(ref _headers, static () => []);
		init => _headers = value;
	}

	/// <summary>
	/// Represents a collection of extensions associated with the operation result.
	/// </summary>
	public ElementCollection Extensions
	{
		get => LazyInitializer.EnsureInitialized(ref _extensions, static () => []);
		init => _extensions = value;
	}

	/// <summary>Whether the result holds headers. Unlike <see cref="Headers"/>, it creates no collection.</summary>
	[JsonIgnore]
	public bool HasHeaders => _headers is { Count: > 0 };

	/// <summary>Whether the result holds errors. Unlike <see cref="Errors"/>, it creates no collection.</summary>
	[JsonIgnore]
	public bool HasErrors => _errors is { Count: > 0 };

	/// <summary>Whether the result holds extensions. Unlike <see cref="Extensions"/>, it creates no collection.</summary>
	[JsonIgnore]
	public bool HasExtensions => _extensions is { Count: > 0 };

	private static bool SameEntries(ElementCollection? left, ElementCollection? right) =>
		left is not { Count: > 0 } ? right is not { Count: > 0 } : right is not null && left.Equals(right);

	// An empty collection hashes to 0, as ElementCollection.GetHashCode gives for no entry.
	private static int EntriesHash(ElementCollection? entries) => entries is null ? 0 : entries.GetHashCode();

	// Pre-sized, under one lock; an empty collection is not copied (created when first used).
	private static ElementCollection? CopyOf(ElementCollection? entries) =>
		entries is { Count: > 0 } ? entries.Copy() : null;

	private protected int CollectionsHash() => HashCode.Combine(EntriesHash(_errors), EntriesHash(_headers), EntriesHash(_extensions));

	/// <summary>
	/// Gets the current value held by the instance.
	/// </summary>
	/// <returns>The value associated with the instance, or null if no value is set.</returns>
	[SuppressMessage("Design", "CA1024:Use properties where appropriate", Justification = "GetObjectValue is intentionally a method for consistency with non-generic access pattern.")]
	public object? GetObjectValue() => Value;

	/// <summary>
	/// Attempts to get the typed value from the result at zero allocation cost in the common success case.
	/// </summary>
	/// <typeparam name="TValue">The expected value type.</typeparam>
	/// <param name="value">The retrieved value, or default if not set or of incompatible type.</param>
	/// <returns>True if a value of the expected type was retrieved; false if no value is set, or the value is not of the expected type.</returns>
	/// <remarks>
	/// This method avoids boxing/unboxing for value types when accessing stored results.
	/// In hot paths that iterate result sequences with known value types, this is faster than the generic
	/// Value property which performs type checks and default conversions.
	/// </remarks>
	public bool TryGetValue<TValue>(out TValue? value)
	{
		if (_isValueSet && _value is TValue typedValue)
		{
			value = typedValue;
			return true;
		}

		value = default;
		return false;
	}

	/// <summary>
	/// Represents an exception associated with the operation result, if any.
	/// </summary>
	[JsonIgnore]
	public Exception? Exception { get; internal set; }

	/// <summary>
	/// Creates a new Result that combines the details of the current instance with those of the specified
	/// Result.
	/// </summary>
	/// <remarks>The status kept is the receiver's, unless <paramref name="other"/> is a failure (a 4xx or 5xx status) and
	/// the receiver is not, or both fail and <paramref name="other"/> has the greater status: the failure wins, then the
	/// higher failure. The title and detail come with the status kept (when both results have it, the non-empty ones of
	/// <paramref name="other"/> first). Errors, headers, extensions, and exception information from both Results are
	/// combined; the location and value are the receiver's.</remarks>
	/// <param name="other">The Result whose properties and error information are combined. Cannot be null.</param>
	/// <returns>A new Result containing merged properties from both instances.</returns>
	public Result Merge(Result other) => Merge(other, MergeStrategy.Concat);

	/// <summary>
	/// Creates a new Result that combines the details of the current instance with those of the specified
	/// Result, using the specified merge strategy for handling duplicate entries.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This overload allows explicit control over how duplicate keys in errors, headers, and extensions
	/// are handled during the merge operation.
	/// </para>
	/// <para>
	/// The status, title and detail are chosen as by <see cref="Merge(Result)"/>. Exception information from both
	/// Results is combined. The merge strategy applies only to errors, headers, and extensions collections.
	/// </para>
	/// </remarks>
	/// <param name="other">The Result whose properties and error information are combined. Cannot be null.</param>
	/// <param name="strategy">The strategy for handling duplicate keys in collections.</param>
	/// <returns>A new Result containing merged properties from both instances.</returns>
	/// <exception cref="InvalidOperationException">
	/// Thrown when <paramref name="strategy"/> is <see cref="MergeStrategy.Throw"/> and duplicate keys are found.
	/// </exception>
	public Result Merge(Result other, MergeStrategy strategy)
	{
		ArgumentNullException.ThrowIfNull(other);

		// The failure wins, then the higher failure; on equal footing the receiver's status is kept. The title and detail
		// come with the status kept: from the result that holds it, the other's non-empty ones first when both hold it.
		bool otherWins = other.IsFailure && (!IsFailure || other.StatusCode > StatusCode);
		bool sameStatus = other.StatusCode == StatusCode;
		Result owner = otherWins ? other : this;

		Result result = new()
		{
			StatusCode = owner.StatusCode,
			Title = sameStatus && !string.IsNullOrEmpty(other.Title) ? other.Title : owner.Title,
			Detail = sameStatus && !string.IsNullOrEmpty(other.Detail) ? other.Detail : owner.Detail,
			Location = Location,
			Value = Value,
			Exception = Exception,
		};

		MergeCollection(ref result._errors, _errors, strategy);
		MergeCollection(ref result._errors, other._errors, strategy);
		MergeCollection(ref result._headers, _headers, strategy);
		MergeCollection(ref result._headers, other._headers, strategy);
		MergeCollection(ref result._extensions, _extensions, strategy);
		MergeCollection(ref result._extensions, other._extensions, strategy);

		if (other.Exception is not null)
		{
			result.WithException(other.Exception);
		}

		return result;
	}

	private static void MergeCollection(ref ElementCollection? targetField, ElementCollection? source, MergeStrategy strategy)
	{
		if (source is not { Count: > 0 })
		{
			return;
		}

		// Under one lock of the target: a key present is concatenated, kept, replaced (moved last) or refused.
		(targetField ??= []).MergeFrom(source, strategy);
	}

	/// <summary>Determines whether the specified Result is equal to the current Result.</summary>
	/// <remarks>See <see cref="Equals(Result?)"/>.</remarks>
	public override bool Equals(object? obj) => Equals(obj as Result);

	/// <summary>Determines whether the specified Result is equal to the current Result (IEquatable implementation).</summary>
	/// <remarks>Two results are equal when they are of the same type (a <see cref="Result"/> never equals a
	/// <see cref="Result{TValue}"/>) and have the same status code, title, detail, location, errors, headers, extensions
	/// and value. The exception is not compared.</remarks>
	public bool Equals(Result? other)
	{
		if (other is null || other.GetType() != GetType())
		{
			return false;
		}

		return StatusCode == other.StatusCode
			&& Title == other.Title
			&& Detail == other.Detail
			&& Location == other.Location
			&& SameEntries(_errors, other._errors)
			&& SameEntries(_headers, other._headers)
			&& SameEntries(_extensions, other._extensions)
			&& ValueEquals(other);
	}

	// The value, compared as the type declares it: Result<TValue> compares its typed Value, where a value never set is
	// the default one. Called with a result of the same runtime type only.
	private protected virtual bool ValueEquals(Result other) => EqualityComparer<object?>.Default.Equals(Value, other.Value);

	/// <inheritdoc/>
	public override int GetHashCode() =>
		HashCode.Combine(StatusCode, Title, Detail, Location, CollectionsHash(), Value);

	/// <summary>Determines whether two Result instances are equal.</summary>
	public static bool operator ==(Result? left, Result? right) =>
		EqualityComparer<Result?>.Default.Equals(left, right);

	/// <summary>Determines whether two Result instances are not equal.</summary>
	public static bool operator !=(Result? left, Result? right) =>
		!EqualityComparer<Result?>.Default.Equals(left, right);

	/// <summary>
	/// Converts the current result to a Result with the specified value.
	/// </summary>
	/// <typeparam name="TValue">The type of the value to include in the result.</typeparam>
	/// <param name="value">The value to include in the result.</param>
	/// <returns>A Result containing the specified value and copied properties from the current instance.</returns>
	public Result<TValue> ToResult<TValue>(object? value = null) =>
		CopyWith(value is TValue typedValue ? typedValue : Value is TValue existingValue ? existingValue : default);

	/// <summary>A copy of this result carrying <paramref name="value"/>, exactly.</summary>
	internal Result<TValue> CopyWith<TValue>(TValue? value) => new()
	{
		StatusCode = StatusCode,
		Title = Title,
		Detail = Detail,
		Location = Location,
		// Copies: the converted result changes its own collections, not this one's; an empty one is created when used.
		_headers = CopyOf(_headers),
		_errors = CopyOf(_errors),
		Exception = Exception,
		_extensions = CopyOf(_extensions),
		Value = value
	};

	/// <summary>
	/// Creates a new ResultException that represents the current result.
	/// </summary>
	/// <returns>An ResultException initialized with the current result.</returns>
	public ResultException ToResultException() => new(this);
}

/// <summary>
/// Represents a result with a strongly-typed value.
/// </summary>
/// <typeparam name="TValue">The type of the result value.</typeparam>
public class Result<TValue> : Result, IEquatable<Result<TValue>>
{
	/// <summary>
	/// Gets or sets the value of the result.
	/// </summary>
	[MaybeNull, AllowNull]
	public new TValue Value
	{
		get => _isValueSet && _value is TValue value ? value : default;
		init => base.Value = value;
	}

	/// <summary>Implicitly wraps a value into a result: a success (200) carrying it, or, for <see langword="null"/>, a
	/// not-found failure (404, <see cref="Result.NotFound{TValue}()"/>).</summary>
	[SuppressMessage("Design", "CA2225", Justification = "Use Result.Success(value) or Result.NotFound<TValue>() as the named alternatives.")]
	public static implicit operator Result<TValue>(TValue? value) =>
		value is null ? Result.NotFound<TValue>() : Result.Success(value);

	/// <summary>Determines whether the specified Result{TValue} is equal to the current Result{TValue} (IEquatable implementation).</summary>
	/// <remarks>As <see cref="Result.Equals(Result?)"/>: the same type, and the values compared with
	/// <see cref="EqualityComparer{T}.Default"/>.</remarks>
	public bool Equals(Result<TValue>? other) => base.Equals(other);

	private protected override bool ValueEquals(Result other) =>
		EqualityComparer<TValue>.Default.Equals(Value, ((Result<TValue>)other).Value);

	/// <summary>Determines whether the specified object is equal to the current Result{TValue}.</summary>
	public override bool Equals(object? obj) => Equals(obj as Result<TValue>);

	/// <summary>Serves as the default hash function.</summary>
	public override int GetHashCode() =>
		HashCode.Combine(StatusCode, Title, Detail, Location, CollectionsHash(), Value);
}

/// <summary>
/// Provides extension methods for mutating Result instances with updated properties or
/// collections using a fluent API.
/// </summary>
/// <remarks>These methods enable a fluent approach to updating Result instances by mutating the
/// specified instance in-place and returning the same instance for chaining.</remarks>
public static partial class ResultExtensions
{
	/// <summary>
	/// Sets the HTTP status code on the specified Result instance and returns it for chaining.
	/// </summary>
	/// <param name="this">The Result instance to update. Cannot be null.</param>
	/// <param name="statusCode">The HTTP status code to assign.</param>
	/// <returns>The same Result instance with the updated status code.</returns>
	public static Result WithStatusCode(this Result @this, HttpStatusCode statusCode)
	{
		ArgumentNullException.ThrowIfNull(@this);
		@this._statusCode = statusCode;
		return @this;
	}

	/// <summary>
	/// Sets the title on the specified Result instance and returns it for chaining.
	/// </summary>
	/// <param name="this">The Result instance to update. Cannot be null.</param>
	/// <param name="title">The title to assign. Cannot be null.</param>
	/// <returns>The same Result instance with the updated title.</returns>
	public static Result WithTitle(this Result @this, string title)
	{
		ArgumentNullException.ThrowIfNull(@this);
		ArgumentNullException.ThrowIfNull(title);

		@this._title = title;

		return @this;
	}

	/// <summary>
	/// Sets the detail message on the specified Result instance and returns it for chaining.
	/// </summary>
	/// <param name="this">The Result instance to update.</param>
	/// <param name="detail">The detail message to associate. Cannot be null.</param>
	/// <returns>The same Result instance with the updated detail.</returns>
	public static Result WithDetail(this Result @this, string detail)
	{
		ArgumentNullException.ThrowIfNull(@this);
		ArgumentNullException.ThrowIfNull(detail);

		@this._detail = detail;
		return @this;
	}

	/// <summary>
	/// Sets the location URI on the specified Result instance and returns it for chaining.
	/// </summary>
	/// <param name="this">The Result instance to update. Cannot be null.</param>
	/// <param name="location">The URI to assign. Cannot be null.</param>
	/// <returns>The same Result instance with the updated location.</returns>
	public static Result WithLocation(this Result @this, Uri location)
	{
		ArgumentNullException.ThrowIfNull(@this);
		ArgumentNullException.ThrowIfNull(location);

		@this._location = location;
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
	/// Adds a header to the specified Result instance and returns it for chaining.
	/// </summary>
	/// <param name="this">The Result instance to update. Cannot be null.</param>
	/// <param name="key">The header name. Cannot be null.</param>
	/// <param name="value">The header value. Cannot be null.</param>
	/// <returns>The same Result instance with the added header.</returns>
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
		ArgumentNullException.ThrowIfNull(headers);

		// An empty source adds nothing: the result's collection is not created for it.
		if (headers.Count > 0)
		{
			@this.Headers.Merge(headers);
		}

		return @this;
	}

	/// <summary>
	/// Adds an extension to the specified Result instance and returns it for chaining.
	/// </summary>
	/// <param name="this">The Result instance to update. Cannot be null.</param>
	/// <param name="key">The extension key. Cannot be null.</param>
	/// <param name="value">The extension value. Cannot be null.</param>
	/// <returns>The same Result instance with the added extension.</returns>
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
		ArgumentNullException.ThrowIfNull(extensions);

		// An empty source adds nothing: the result's collection is not created for it.
		if (extensions.Count > 0)
		{
			@this.Extensions.Merge(extensions);
		}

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
		ArgumentNullException.ThrowIfNull(errors);

		// An empty source adds nothing: the result's collection is not created for it.
		if (errors.Count > 0)
		{
			@this.Errors.AddRange(errors);
		}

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

	/// <summary>
	/// Adds an error entry with the specified key and error message to the failure result and returns a typed result.
	/// </summary>
	public static Result<TValue> WithError<TValue>(this Result<TValue> @this, string key, string error)
	{
		WithError((Result)@this, key, error);
		return @this;
	}

	/// <summary>
	/// Adds an error to the failure result and returns a typed result.
	/// </summary>
	public static Result<TValue> WithError<TValue>(this Result<TValue> @this, ElementEntry error)
	{
		WithError((Result)@this, error);
		return @this;
	}

	/// <summary>
	/// Adds the specified collection of errors to the current failure result and returns a typed result.
	/// </summary>
	public static Result<TValue> WithErrors<TValue>(this Result<TValue> @this, ElementCollection errors)
	{
		WithErrors((Result)@this, errors);
		return @this;
	}

	/// <summary>
	/// Creates a Result instance with the specified exception attached and returns a typed result.
	/// </summary>
	public static Result<TValue> WithException<TValue>(this Result<TValue> @this, Exception exception)
	{
		WithException((Result)@this, exception);
		return @this;
	}

	/// <summary>Evaluates the result and returns one of two values based on success or failure.</summary>
	/// <remarks>A success may carry no value (<see cref="Result.NoContent{TValue}"/>, <see cref="Result.Accepted{TValue}"/>):
	/// <paramref name="ok"/> then receives the default value. <paramref name="fail"/> receives every result that is not
	/// a success (2xx): a failure, and also a redirect (3xx) or an informational result.</remarks>
	public static TResult Match<TValue, TResult>(
		this Result<TValue> @this,
		Func<TValue?, TResult> ok,
		Func<Result, TResult> fail)
	{
		ArgumentNullException.ThrowIfNull(@this);
		ArgumentNullException.ThrowIfNull(ok);
		ArgumentNullException.ThrowIfNull(fail);

		return @this.IsSuccess ? ok(@this.Value) : fail(@this);
	}

	/// <summary>Executes one of two actions based on result success or failure.</summary>
	/// <remarks>A success may carry no value: <paramref name="ok"/> then receives the default value.
	/// <paramref name="fail"/> receives every result that is not a success (2xx): a failure, and also a redirect (3xx) or
	/// an informational result.</remarks>
	public static void Switch<TValue>(
		this Result<TValue> @this,
		Action<TValue?> ok,
		Action<Result> fail)
	{
		ArgumentNullException.ThrowIfNull(@this);
		ArgumentNullException.ThrowIfNull(ok);
		ArgumentNullException.ThrowIfNull(fail);

		if (@this.IsSuccess)
		{
			ok(@this.Value);
		}
		else
		{
			fail(@this);
		}
	}

	/// <summary>Transforms the value of a successful result using the specified mapper.</summary>
	/// <remarks>The mapped result keeps everything else the result carries: its status, title, detail, location, errors,
	/// headers, extensions (copies) and exception. A failure is converted as it is. A success may carry no value:
	/// <paramref name="mapper"/> then receives the default value. A result that is not a success (2xx) is carried over
	/// unchanged: a failure, and also a redirect (3xx) or an informational result.</remarks>
	public static Result<TResult> Map<TValue, TResult>(
		this Result<TValue> @this,
		Func<TValue?, TResult> mapper)
	{
		ArgumentNullException.ThrowIfNull(@this);
		ArgumentNullException.ThrowIfNull(mapper);

		return @this.IsSuccess
			? @this.CopyWith(mapper(@this.Value))
			: @this.ToResult<TResult>();
	}

	/// <summary>Chains a result-returning operation onto a successful result.</summary>
	/// <remarks>A success may carry no value: <paramref name="binder"/> then receives the default value. A result that is
	/// not a success (2xx) is carried over unchanged: a failure, and also a redirect (3xx) or an informational
	/// result.</remarks>
	public static Result<TResult> Bind<TValue, TResult>(
		this Result<TValue> @this,
		Func<TValue?, Result<TResult>> binder)
	{
		ArgumentNullException.ThrowIfNull(@this);
		ArgumentNullException.ThrowIfNull(binder);

		return @this.IsSuccess
			? binder(@this.Value)
			: @this.ToResult<TResult>();
	}

	/// <summary>LINQ Select — transforms the value of a successful result.</summary>
	/// <remarks>A result that is not a success (2xx) is carried over unchanged: a failure, and also a redirect (3xx) or
	/// an informational result.</remarks>
	public static Result<TResult> Select<TValue, TResult>(
		this Result<TValue> @this,
		Func<TValue?, TResult> selector) =>
		@this.Map(selector);

	/// <summary>LINQ SelectMany — projects a result into another result and flattens the result.</summary>
	/// <remarks>A result that is not a success (2xx) is carried over unchanged: a failure, and also a redirect (3xx) or
	/// an informational result.</remarks>
	public static Result<TResult> SelectMany<TValue, TIntermediate, TResult>(
		this Result<TValue> @this,
		Func<TValue?, Result<TIntermediate>> binder,
		Func<TValue?, TIntermediate?, TResult> resultSelector)
	{
		ArgumentNullException.ThrowIfNull(@this);
		ArgumentNullException.ThrowIfNull(binder);
		ArgumentNullException.ThrowIfNull(resultSelector);

		return @this.IsSuccess
			? binder(@this.Value).Map(intermediate => resultSelector(@this.Value, intermediate))
			: @this.ToResult<TResult>();
	}
}
