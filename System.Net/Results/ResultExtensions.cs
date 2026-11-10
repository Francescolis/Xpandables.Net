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
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Primitives;

namespace System.Results;

/// <summary>
/// Provides extension methods for executing operations and capturing their results, converting exceptions to Result
/// objects instead of throwing.
/// </summary>
public static partial class ResultExtensions
{
	private const string ValidationErrorsTitle = "One or more validation errors occurred.";

	/// <summary>
	/// Converts a collection of validation results into a structured Result object that represents a bad request.
	/// </summary>
	/// <remarks>Throws an ArgumentNullException if the validations parameter is null and an
	/// ArgumentOutOfRangeException if the collection is empty. The error keys are the JSON names of the members (see
	/// <see cref="ValidationResultExtensions"/>).</remarks>
	/// <param name="validations">The collection of validation results to be processed. Cannot be null or empty.</param>
	/// <param name="namingPolicy">The policy of the member names; <see langword="null"/> applies
	/// <see cref="JsonNamingPolicy.CamelCase"/>, the ASP.NET Core web default.</param>
	/// <returns>A Result object that encapsulates the bad request status, including a title, detail message, and any associated
	/// validation errors.</returns>
	public static Result ToResult(this IEnumerable<ValidationResult> validations, JsonNamingPolicy? namingPolicy = null)
	{
		ArgumentNullException.ThrowIfNull(validations);
		if (!validations.Any())
		{
			throw new ArgumentOutOfRangeException(nameof(validations), "Validations cannot be empty.");
		}

		var elements = validations.ToElementCollection(namingPolicy);
		return Result
			.Failure()
			.WithTitle(ValidationErrorsTitle)
			.WithDetail(HttpStatusCode.BadRequest.Detail)
			.WithErrors(elements);
	}

	/// <summary>
	/// Converts a ValidationException into a Result object that encapsulates validation error details.
	/// </summary>
	/// <remarks>This method throws an ArgumentNullException if the provided exception is null, and an
	/// ArgumentOutOfRangeException if the validation result indicates success, meaning there are no validation errors to
	/// report.</remarks>
	/// <param name="exception">The ValidationException to convert. Cannot be null and must contain validation errors.</param>
	/// <param name="namingPolicy">The policy of the member names; <see langword="null"/> applies
	/// <see cref="JsonNamingPolicy.CamelCase"/>.</param>
	/// <returns>A Result object representing the failure state, including the HTTP status code, a title indicating validation
	/// errors, and a collection of validation error details.</returns>
	public static Result ToResult(this ValidationException exception, JsonNamingPolicy? namingPolicy = null)
	{
		ArgumentNullException.ThrowIfNull(exception);

		if (exception is MultipleValidationException multiEx)
		{
			return multiEx.ValidationResults.ToResult(namingPolicy);
		}

		ArgumentOutOfRangeException.ThrowIfEqual(exception.ValidationResult, ValidationResult.Success);

		HttpStatusCode statusCode = exception.GetHttpStatusCode();
		var elements = exception.ValidationResult.ToElementCollection(namingPolicy);

		return Result
			.Failure(statusCode)
			.WithTitle(ValidationErrorsTitle)
			.WithDetail(statusCode.Detail)
			.WithErrors(elements);
	}

	/// <summary>
	/// Creates an <see cref="Result"/> representing the outcome of the current exception, optionally using
	/// a specified HTTP status code and reason phrase.
	/// </summary>
	/// <remarks>The exception message never reaches the result by itself: pass it as <paramref name="reason"/> when the
	/// audience may see it (Xpandables.AspNetCore.Net does so in development only). The exception is kept on the
	/// result, and its errors come from <see cref="ExceptionExtensions.GetElementEntries(Exception, JsonNamingPolicy)"/>.
	/// <para>Two exceptions are converted differently, ignoring <paramref name="statusCode"/> and
	/// <paramref name="reason"/> and without attaching the exception: a <see cref="ResultException"/> becomes a failure
	/// with its result's status code, that code's title and detail, and its result's errors, extensions and headers; a
	/// <see cref="ValidationException"/> becomes a 400 titled <c>One or more validation errors occurred.</c> with its
	/// validation results as errors.</para></remarks>
	/// <param name="exception">The exception to convert into a result. Cannot be null.</param>
	/// <param name="statusCode">The HTTP status code to associate with the operation result. If <see langword="null"/>, the status code is
	/// determined from the exception.</param>
	/// <param name="reason">The title of the result. If <see langword="null"/>, the title of the status code is used.</param>
	/// <param name="namingPolicy">The policy of the validation error keys (those of a <see cref="ValidationException"/>, also
	/// nested in the exception); <see langword="null"/> applies <see cref="JsonNamingPolicy.CamelCase"/>.</param>
	/// <returns>A <see cref="Result"/> describing the failure, including status code, error details, and exception
	/// information.</returns>
	public static Result ToResult(
		this Exception exception,
		HttpStatusCode? statusCode = null,
		string? reason = default,
		JsonNamingPolicy? namingPolicy = null)
	{
		ArgumentNullException.ThrowIfNull(exception);

		if (exception is ResultException resultException)
		{
			Result executionResult = resultException.Result;
			Result converted = Result
				.Failure(executionResult.StatusCode)
				.WithTitle(executionResult.StatusCode.Title)
				.WithDetail(executionResult.StatusCode.Detail);

			// Read through the flags: a collection the source does not hold is created on neither result.
			if (executionResult.HasErrors)
			{
				converted = converted.WithErrors(executionResult.Errors);
			}

			if (executionResult.HasExtensions)
			{
				converted = converted.WithExtensions(executionResult.Extensions);
			}

			return executionResult.HasHeaders ? converted.WithHeaders(executionResult.Headers) : converted;
		}

		if (exception is ValidationException validationException)
		{
			return validationException.ToResult(namingPolicy);
		}

		statusCode ??= exception.GetHttpStatusCode();
		Result failure = Result
			.Failure(statusCode.Value)
			.WithTitle(reason ?? statusCode.Value.Title)
			.WithDetail(statusCode.Value.Detail)
			.WithException(exception);

		// Errors only when the exception carries some: an empty collection is not created.
		return ExceptionExtensions.ElementEntriesOrNull(exception, namingPolicy) is { } errors ? failure.WithErrors(errors) : failure;
	}


	/// <summary>
	/// Attempts to execute the specified action and returns a Result indicating success or failure.
	/// </summary>
	/// <param name="action">The action to execute. Cannot be null.</param>
	/// <returns>A Result that represents the outcome of the action. Indicates whether the action completed
	/// successfully or an error occurred.</returns>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Try turns any exception into a failure result; a ResultException is caught first and keeps its own result.")]
	public static Result Try(this Action action)
	{
		ArgumentNullException.ThrowIfNull(action);

		try
		{
			action();
			return Result.Success();
		}
		catch (ResultException executionException)
		{
			return executionException.Result;
		}
		catch (Exception exception)
		{
			return exception.ToResult();
		}
	}

	/// <summary>
	/// Attempts to execute the specified function and returns a Result containing the outcome and result
	/// value.
	/// </summary>
	/// <typeparam name="TResult">The type of the value returned by the function.</typeparam>
	/// <param name="func">The function to execute. Cannot be null.</param>
	/// <returns>An <see cref="Result{TValue}"/> that contains the result of the function operation and information about success or
	/// failure.</returns>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Try turns any exception into a failure result; a ResultException is caught first and keeps its own result.")]
	public static Result<TResult> Try<TResult>(this Func<TResult> func)
	{
		ArgumentNullException.ThrowIfNull(func);

		try
		{
			return Result.Success(func());
		}
		catch (ResultException executionException)
		{
			return executionException.Result.ToResult<TResult>();
		}
		catch (Exception exception)
		{
			return exception.ToResult().ToResult<TResult>();
		}
	}

	/// <summary>
	/// Attempts to execute the specified action with the provided argument and returns a Result indicating
	/// success or failure.
	/// </summary>
	/// <typeparam name="T">The type of the argument to be passed to the action.</typeparam>
	/// <param name="action">The action to execute. Cannot be null.</param>
	/// <param name="args">The argument to pass to the action when it is invoked.</param>
	/// <returns>A Result that represents the outcome of the attempted operation. Indicates whether the action
	/// completed successfully or an error occurred.</returns>
	public static Result Try<T>(this Action<T> action, T args)
	{
		ArgumentNullException.ThrowIfNull(action);
		return Try(() => action(args));
	}

	/// <summary>
	/// Attempts to execute the specified asynchronous task and returns an Result indicating the outcome.
	/// </summary>
	/// <remarks>If the task throws an ResultException, the associated Result is returned.
	/// For other exceptions, the exception is converted to an Result. This method enables consistent error
	/// handling for asynchronous operations.</remarks>
	/// <param name="task">The task to execute asynchronously. Cannot be null.</param>
	/// <returns>An Result representing the result of the task operation. Returns an Result with success status
	/// if the task completes successfully; otherwise, returns an Result describing the error.</returns>
	public static Task<Result> TryAsync(this Task task)
	{
		ArgumentNullException.ThrowIfNull(task);
		return TryCoreAsync(task);
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Try turns any exception into a failure result; a ResultException is caught first and keeps its own result.")]
	private static async Task<Result> TryCoreAsync(Task task)
	{
		try
		{
			await task.ConfigureAwait(false);
			return Result.Success();
		}
		catch (ResultException executionException)
		{
			return executionException.Result;
		}
		catch (Exception exception)
		{
			return exception.ToResult();
		}
	}

	/// <summary>
	/// Attempts to execute the specified asynchronous task and returns an Result containing the outcome,
	/// capturing both successful results and exceptions.
	/// </summary>
	/// <remarks>If the task completes successfully, the returned Result contains the result. If the
	/// task throws an exception, the Result encapsulates the exception information, allowing callers to handle
	/// errors without throwing exceptions. This method is useful for scenarios where exception handling should be
	/// managed through result objects rather than control flow.</remarks>
	/// <typeparam name="TValue">The type of the value produced by the asynchronous task.</typeparam>
	/// <param name="task">The task to execute asynchronously. Cannot be null.</param>
	/// <returns>An <see cref="Result{TValue}"/> representing either the successful result of the task or details about any exception
	/// that occurred during operation.</returns>
	public static Task<Result<TValue>> TryAsync<TValue>(this Task<TValue> task)
	{
		ArgumentNullException.ThrowIfNull(task);
		return TryCoreAsync(task);
	}

	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Try turns any exception into a failure result; a ResultException is caught first and keeps its own result.")]
	private static async Task<Result<TValue>> TryCoreAsync<TValue>(Task<TValue> task)
	{
		try
		{
			TValue result = await task.ConfigureAwait(false);
			return Result.Success(result);
		}
		catch (ResultException executionException)
		{
			return executionException.Result.ToResult<TValue>();
		}
		catch (Exception exception)
		{
			return exception.ToResult().ToResult<TValue>();
		}
	}

	/// <summary>
	/// Extracts the <c>errors</c> section from a problem-details JSON payload embedded in a message.
	/// </summary>
	/// <param name="message">The message that may contain a problem-details JSON payload.</param>
	/// <returns>The extracted <see cref="ElementCollection"/> or an empty collection when unavailable.</returns>
	public static ElementCollection ToErrors(this string message)
	{
		ArgumentNullException.ThrowIfNull(message);
		return ErrorsOrNull(message) ?? [];
	}

	/// <summary>The errors of <see cref="ToErrors"/>, or <see langword="null"/> when there are none.</summary>
	internal static ElementCollection? ErrorsOrNull(string message) =>
		TryParseProblemDetails(message, out _, out _, out _, out ElementCollection? errors, out _, out _) ? errors : null;

	/// <summary>
	/// Creates a <see cref="Result"/> from a plain message or an embedded problem-details JSON payload.
	/// </summary>
	/// <param name="message">The message to convert into a failure result.</param>
	/// <returns>A <see cref="Result"/> containing the parsed status, title, detail, and errors when available.</returns>
	public static Result ToResult(this string message)
	{
		ArgumentNullException.ThrowIfNull(message);

		if (!TryParseProblemDetails(
			message,
			out HttpStatusCode statusCode,
			out string title,
			out string detail,
			out ElementCollection? errors,
			out Uri? location,
			out ElementCollection? extensions))
		{
			return CreateDefaultFailure(message);
		}

		return FromProblemDetails(statusCode, title, detail, errors, location, extensions);
	}

	/// <summary>
	/// Creates a <see cref="Result"/> from UTF-8 content: a problem-details object (after an optional BOM and white space)
	/// is parsed from the bytes without decoding them; any other content is decoded and read as
	/// <see cref="ToResult(string)"/> reads it (a status prefix or an embedded payload included).
	/// </summary>
	/// <param name="utf8Content">The content, in UTF-8.</param>
	/// <returns>A <see cref="Result"/> containing the parsed status, title, detail, errors and extensions when available.</returns>
	public static Result ToResult(this ReadOnlySpan<byte> utf8Content)
	{
		ReadOnlySpan<byte> content = utf8Content.StartsWith(Utf8Bom) ? utf8Content[Utf8Bom.Length..] : utf8Content;
		ReadOnlySpan<byte> json = content.TrimStart(" \t\r\n"u8);

		if (json.Length > 0 && json[0] == (byte)'{'
			&& TryParseProblemDetailsUtf8(json, message: null, out HttpStatusCode statusCode, out string title, out string detail,
				out ElementCollection? errors, out Uri? location, out ElementCollection? extensions))
		{
			return FromProblemDetails(statusCode, title, detail, errors, location, extensions);
		}

		return Encoding.UTF8.GetString(content).ToResult();
	}

	private static ReadOnlySpan<byte> Utf8Bom => [0xEF, 0xBB, 0xBF];

	// The collections read are the result's own: handed over, not copied (null: none, created when first used).
	private static Result FromProblemDetails(
		HttpStatusCode statusCode,
		string title,
		string detail,
		ElementCollection? errors,
		Uri? location,
		ElementCollection? extensions) =>
		new()
		{
			StatusCode = statusCode,
			Title = title,
			Detail = detail,
			Location = location,
			Errors = errors!,
			Extensions = extensions!,
		};

	private static bool TryParseProblemDetails(
		string message,
		out HttpStatusCode statusCode,
		out string title,
		out string detail,
		out ElementCollection? errors,
		out Uri? location,
		out ElementCollection? extensions)
	{
		statusCode = HttpStatusCode.BadRequest;
		title = string.Empty;
		detail = string.Empty;
		errors = null;
		location = null;
		extensions = null;

		if (!JsonPayloadParser.TryGetJsonPayload(message, out string jsonPayload))
		{
			return false;
		}

		// Read once, as UTF-8, from a pooled buffer of the payload's size, cleared before it goes back (problem details carry
		// what users sent): the known members' values are kept as ranges of it and read after the pass, every other member
		// becomes an extension as it is met. Text that is not valid UTF-16 is not problem details.
		byte[]? buffer = null;
		int written = 0;
		try
		{
			buffer = ArrayPool<byte>.Shared.Rent(StrictUtf8.GetByteCount(jsonPayload));
			written = StrictUtf8.GetBytes(jsonPayload, buffer);
			return TryParseProblemDetailsUtf8(
				buffer.AsSpan(0, written), message, out statusCode, out title, out detail, out errors, out location, out extensions);
		}
		catch (ArgumentException)
		{
			// Text that is not valid UTF-16 (EncoderFallbackException).
			return false;
		}
		finally
		{
			if (buffer is not null)
			{
				buffer.AsSpan(0, written).Clear();
				ArrayPool<byte>.Shared.Return(buffer);
			}
		}
	}

	// One pass over the UTF-8 JSON object. The status falls back to the prefix of message ("400: {...}") when there is one.
	private static bool TryParseProblemDetailsUtf8(
		ReadOnlySpan<byte> json,
		string? message,
		out HttpStatusCode statusCode,
		out string title,
		out string detail,
		out ElementCollection? errors,
		out Uri? location,
		out ElementCollection? extensions)
	{
		statusCode = HttpStatusCode.BadRequest;
		title = string.Empty;
		detail = string.Empty;
		errors = null;
		location = null;
		extensions = null;

		try
		{
			var reader = new Utf8JsonReader(json);
			if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
			{
				return false;
			}

			// One pass: each known field is taken from its first match ignoring case, unless a match of its exact name
			// comes, which wins (the last one, when the name is repeated); every other property is an extension.
			Span<Range> fields = stackalloc Range[KnownFields.Length];
			Span<byte> found = stackalloc byte[KnownFields.Length];
			while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
			{
				int field = KnownField(ref reader, out bool exact);
				string? name = field < 0 ? reader.GetString() : null;
				Range value = ReadValue(ref reader);
				if (field < 0)
				{
					AddEntry(ref extensions, name!, json[value], includeNonStringValues: true);
				}
				else if (found[field] == 0 || exact)
				{
					fields[field] = value;
					found[field] = exact ? (byte)2 : (byte)1;
				}
			}

			// The whole payload is one object: anything after it is not problem details.
			if (reader.TokenType != JsonTokenType.EndObject || reader.Read())
			{
				return false;
			}

			statusCode = found[StatusField] != 0 && TryGetStatusCode(json[fields[StatusField]], out HttpStatusCode parsedStatusCode)
				? parsedStatusCode
				: message is not null && TryExtractStatusCodeFromPrefix(message, out HttpStatusCode prefixStatusCode)
					? prefixStatusCode
					: HttpStatusCode.BadRequest;
			title = found[TitleField] != 0 && NonBlankString(json[fields[TitleField]]) is { } parsedTitle
				? parsedTitle
				: statusCode.Title;
			detail = found[DetailField] != 0 && NonBlankString(json[fields[DetailField]]) is { } parsedDetail
				? parsedDetail
				: statusCode.Detail;
			if (found[ErrorsField] != 0)
			{
				errors = ReadEntries(json[fields[ErrorsField]]);
			}

			if (found[InstanceField] != 0
				&& NonBlankString(json[fields[InstanceField]]) is { } instance
				&& Uri.TryCreate(instance, UriKind.RelativeOrAbsolute, out Uri? uri))
			{
				location = uri;
			}

			return true;
		}
		catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
		{
			// Invalid JSON, or a value of an unexpected kind.
			return false;
		}
	}

	// Throws on text that is not valid UTF-16 (a lone surrogate), as JsonDocument does.
	private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

	// The problem-details fields, in the order of the indexes below; "type" is known so that it is not an extension.
	private static readonly string[] KnownFields = ["type", "title", "status", "detail", "instance", "errors"];
	private static readonly byte[][] KnownFieldsUtf8 = [.. KnownFields.Select(static field => Encoding.UTF8.GetBytes(field))];
	private const int TitleField = 1;
	private const int StatusField = 2;
	private const int DetailField = 3;
	private const int InstanceField = 4;
	private const int ErrorsField = 5;

	/// <summary>The known field the current property name is, ignoring case (<paramref name="exact"/> when the casing is
	/// the field's own), or -1: compared as UTF-8, read as a string only when escaped.</summary>
	private static int KnownField(ref Utf8JsonReader reader, out bool exact)
	{
		string? name = reader.ValueIsEscaped || reader.HasValueSequence ? reader.GetString() : null;
		for (int index = 0; index < KnownFields.Length; index++)
		{
			exact = name is null ? reader.ValueSpan.SequenceEqual(KnownFieldsUtf8[index]) : string.Equals(name, KnownFields[index], StringComparison.Ordinal);
			if (exact
				|| (name is null
					? Ascii.EqualsIgnoreCase(reader.ValueSpan, KnownFieldsUtf8[index])
					: Ascii.EqualsIgnoreCase(name, KnownFields[index])))
			{
				return index;
			}
		}

		exact = false;
		return -1;
	}

	/// <summary>Moves past the value of the current property and returns its range: its JSON text, as written.</summary>
	private static Range ReadValue(ref Utf8JsonReader reader)
	{
		_ = reader.Read();
		int start = (int)reader.TokenStartIndex;
		reader.Skip();
		return start..(int)reader.BytesConsumed;
	}

	/// <summary>Positions a reader on the first token of <paramref name="value"/>.</summary>
	private static Utf8JsonReader ValueReader(ReadOnlySpan<byte> value)
	{
		var reader = new Utf8JsonReader(value);
		_ = reader.Read();
		return reader;
	}

	private static string? NonBlankString(ReadOnlySpan<byte> value)
	{
		Utf8JsonReader reader = ValueReader(value);
		return reader.TokenType == JsonTokenType.String && reader.GetString() is { } text && !string.IsNullOrWhiteSpace(text)
			? text
			: null;
	}

	private static Result CreateDefaultFailure(string message) =>
		Result
			.Failure()
			.WithTitle(message)
			.WithDetail(HttpStatusCode.BadRequest.Detail);

	/// <summary>
	/// Reads an HTTP status code from a status value: a number that names a defined <see cref="HttpStatusCode"/>.
	/// </summary>
	private static bool TryGetStatusCode(ReadOnlySpan<byte> value, out HttpStatusCode statusCode)
	{
		statusCode = HttpStatusCode.BadRequest;
		Utf8JsonReader reader = ValueReader(value);
		if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int statusValue)
			&& Enum.IsDefined((HttpStatusCode)statusValue))
		{
			statusCode = (HttpStatusCode)statusValue;
			return true;
		}

		return false;
	}

	/// <summary>
	/// Reads the members of an <c>errors</c> object into an <see cref="ElementCollection"/>, created with its first entry
	/// (<see cref="AddEntry"/> says which values are kept); anything other than an object holds none.
	/// </summary>
	private static ElementCollection? ReadEntries(ReadOnlySpan<byte> value)
	{
		Utf8JsonReader reader = ValueReader(value);
		if (reader.TokenType != JsonTokenType.StartObject)
		{
			return null;
		}

		ElementCollection? entries = null;
		while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
		{
			string name = reader.GetString()!;
			Range member = ReadValue(ref reader);
			AddEntry(ref entries, name, value[member], includeNonStringValues: false);
		}

		return entries;
	}

	/// <summary>
	/// Adds one member to <paramref name="entries"/>, created when the first is added. String values and arrays are
	/// kept; blank names and blank values are skipped. When <paramref name="includeNonStringValues"/> is
	/// <see langword="true"/>, numbers, booleans and objects (and non-string array items) are kept as their JSON text;
	/// otherwise they are skipped.
	/// </summary>
	private static void AddEntry(ref ElementCollection? entries, string name, ReadOnlySpan<byte> value, bool includeNonStringValues)
	{
		if (string.IsNullOrWhiteSpace(name))
		{
			return;
		}

		Utf8JsonReader reader = ValueReader(value);
		switch (reader.TokenType)
		{
			case JsonTokenType.String:
			{
				string? text = reader.GetString();
				if (!string.IsNullOrWhiteSpace(text))
				{
					(entries ??= []).Add(new ElementEntry(name, text));
				}

				break;
			}
			case JsonTokenType.StartArray:
			{
				string? first = null;
				List<string>? values = null;
				while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
				{
					string? itemText;
					if (reader.TokenType == JsonTokenType.String)
					{
						itemText = reader.GetString();
					}
					else
					{
						int start = (int)reader.TokenStartIndex;
						reader.Skip();
						itemText = includeNonStringValues ? Encoding.UTF8.GetString(value[start..(int)reader.BytesConsumed]) : null;
					}

					if (string.IsNullOrWhiteSpace(itemText))
					{
						continue;
					}

					// One value is kept without a list or an array.
					if (first is null)
					{
						first = itemText;
					}
					else
					{
						(values ??= [first]).Add(itemText);
					}
				}

				if (first is not null)
				{
					(entries ??= []).Add(new ElementEntry(name, values is null ? new StringValues(first) : new StringValues([.. values])));
				}

				break;
			}
			case JsonTokenType.Number or JsonTokenType.True or JsonTokenType.False or JsonTokenType.StartObject
				when includeNonStringValues:
				(entries ??= []).Add(new ElementEntry(name, Encoding.UTF8.GetString(value)));
				break;
		}
	}


	private static bool TryExtractStatusCodeFromPrefix(string message, out HttpStatusCode statusCode)
	{
		statusCode = HttpStatusCode.BadRequest;

		// Pattern: "Response status code does not indicate success: 409 (Conflict)."
		ReadOnlySpan<char> span = message.AsSpan();
		int colonIndex = span.IndexOf(':');
		if (colonIndex < 0)
		{
			return false;
		}

		ReadOnlySpan<char> afterColon = span[(colonIndex + 1)..].TrimStart();
		int spaceIndex = afterColon.IndexOf(' ');
		if (spaceIndex < 0)
		{
			return false;
		}

		ReadOnlySpan<char> statusCodeSpan = afterColon[..spaceIndex];
		if (int.TryParse(statusCodeSpan, out int statusValue) && Enum.IsDefined((HttpStatusCode)statusValue))
		{
			statusCode = (HttpStatusCode)statusValue;
			return true;
		}

		return false;
	}
}
