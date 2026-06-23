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
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text.Json;

namespace System.Results;

/// <summary>
/// Provides extension methods for executing operations and capturing their results, converting exceptions to Result
/// objects instead of throwing.
/// </summary>
public static partial class ResultExtensions
{
	/// <summary>
	/// Converts a collection of validation results into a structured Result object that represents a bad request.
	/// </summary>
	/// <remarks>Throws an ArgumentNullException if the validations parameter is null and an
	/// ArgumentOutOfRangeException if the collection is empty. This method is intended for use in API scenarios where
	/// validation errors need to be returned in a standardized format.</remarks>
	/// <param name="validations">The collection of validation results to be processed. Cannot be null or empty.</param>
	/// <returns>A Result object that encapsulates the bad request status, including a title, detail message, and any associated
	/// validation errors.</returns>
	[Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0011:Add braces", Justification = "<Pending>")]
	public static Result ToResult(this IEnumerable<ValidationResult> validations)
	{
		ArgumentNullException.ThrowIfNull(validations);
		if (!validations.Any())
			throw new ArgumentOutOfRangeException(nameof(validations), "Validations cannot be empty.");

		var elements = validations.ToElementCollection();
		return Result
			.Failure()
			.WithTitle("one or more validation errors occurred.")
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
	/// <returns>A Result object representing the failure state, including the HTTP status code, a title indicating validation
	/// errors, and a collection of validation error details.</returns>
	public static Result ToResult(this ValidationException exception)
	{
		ArgumentNullException.ThrowIfNull(exception);
		ArgumentOutOfRangeException.ThrowIfEqual(exception.ValidationResult, ValidationResult.Success);

		HttpStatusCode statusCode = exception.GetHttpStatusCode();
		var elements = exception.ValidationResult.ToElementCollection();

		return Result
			.Failure(statusCode)
			.WithTitle("one or more validation errors occurred.")
			.WithDetail(statusCode.Detail)
			.WithErrors(elements);
	}

	/// <summary>
	/// Creates an <see cref="Result"/> representing the outcome of the current exception, optionally using
	/// a specified HTTP status code and reason phrase.
	/// </summary>
	/// <remarks>In development environments, the operation result includes detailed exception
	/// information for easier debugging. In other environments, only generic error details are provided to avoid
	/// exposing sensitive information.</remarks>
	/// <param name="exception">The exception to convert into a result. Cannot be null.</param>
	/// <param name="statusCode">The HTTP status code to associate with the operation result. If <see langword="null"/>, the status code is
	/// determined from the exception.</param>
	/// <param name="reason">An optional reason phrase to include in the operation result. If <see langword="null"/>, the exception
	/// message or status code title is used depending on the environment.</param>
	/// <returns>A <see cref="Result"/> describing the failure, including status code, error details, and exception
	/// information.</returns>
	public static Result ToResult(
		this Exception exception,
		HttpStatusCode? statusCode = null,
		string? reason = default)
	{
		ArgumentNullException.ThrowIfNull(exception);

		bool isDevelopment = (Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
			?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Development") == "Development";

		if (exception is ResultException resultException)
		{
			using Result executionResult = resultException.Result;
			return Result
				.Failure(executionResult.StatusCode)
				.WithTitle(executionResult.StatusCode.Title)
				.WithDetail(executionResult.StatusCode.Detail)
				.WithErrors(executionResult.Errors)
				.WithExtensions(executionResult.Extensions)
				.WithHeaders(executionResult.Headers);
		}

		statusCode ??= exception.GetHttpStatusCode();

		if (exception is ValidationException validationException)
		{
			statusCode = validationException.GetHttpStatusCode();
			using var result = validationException.ToResult();
			return Result
				.Failure(statusCode.Value)
				.WithTitle("one or more validation errors occurred.")
				.WithDetail(statusCode.Value.Detail)
				.WithErrors(result.Errors);
		}

		return Result
			.Failure(statusCode.Value)
			.WithTitle(isDevelopment ? reason ?? exception.Message : statusCode.Value.Title)
			.WithDetail(statusCode.Value.Detail)
			.WithException(exception)
			.WithErrors(exception.GetElementEntries());
	}


	/// <summary>
	/// Attempts to execute the specified action and returns a Result indicating success or failure.
	/// </summary>
	/// <param name="action">The action to execute. Cannot be null.</param>
	/// <returns>A Result that represents the outcome of the action. Indicates whether the action completed
	/// successfully or an error occurred.</returns>
	public static Result Try(this Action action)
	{
		return Try(() => action());
	}

	/// <summary>
	/// Attempts to execute the specified function and returns a Result containing the outcome and result
	/// value.
	/// </summary>
	/// <typeparam name="TResult">The type of the value returned by the function.</typeparam>
	/// <param name="func">The function to execute. Cannot be null.</param>
	/// <returns>An <see cref="Result{TValue}"/> that contains the result of the function operation and information about success or
	/// failure.</returns>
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
			when (exception is not ResultException)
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
	public static async Task<Result> TryAsync(this Task task)
	{
		ArgumentNullException.ThrowIfNull(task);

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
			when (exception is not ResultException)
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
	public static async Task<Result<TValue>> TryAsync<TValue>(
		this Task<TValue> task)
	{
		ArgumentNullException.ThrowIfNull(task);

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
			when (exception is not ResultException)
		{
			return exception.ToResult().ToResult<TValue>();
		}
	}

	/// <summary>
	/// Extracts the <c>errors</c> section from a problem-details JSON payload embedded in a message.
	/// </summary>
	/// <param name="message">The message that may contain a problem-details JSON payload.</param>
	/// <returns>The extracted <see cref="ElementCollection"/> or <see cref="ElementCollection.Empty"/> when unavailable.</returns>
	public static ElementCollection ToErrors(this string message)
	{
		ArgumentNullException.ThrowIfNull(message);

		return TryParseProblemDetails(
			message,
			out _,
			out _,
			out _,
			out ElementCollection errors)
			? errors
			: ElementCollection.Empty;
	}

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
			out ElementCollection errors))
		{
			return CreateDefaultFailure(message);
		}

		return Result
			.Failure(statusCode)
			.WithTitle(title)
			.WithDetail(detail)
			.WithErrors(errors);
	}

	private static bool TryParseProblemDetails(
		string message,
		out HttpStatusCode statusCode,
		out string title,
		out string detail,
		out ElementCollection errors)
	{
		statusCode = HttpStatusCode.BadRequest;
		title = string.Empty;
		detail = string.Empty;
		errors = ElementCollection.Empty;

		if (!TryGetJsonPayload(message, out string jsonPayload))
		{
			return false;
		}

#pragma warning disable CA1031 // Do not catch general exception types
		try
		{
			using var document = JsonDocument.Parse(jsonPayload);
			JsonElement root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object)
			{
				return false;
			}

			statusCode = TryGetStatusCode(root, out HttpStatusCode parsedStatusCode)
				? parsedStatusCode
				: TryExtractStatusCodeFromPrefix(message, out HttpStatusCode prefixStatusCode)
					? prefixStatusCode
					: HttpStatusCode.BadRequest;
			title = TryGetStringPropertyIgnoreCase(root, "title", out string? parsedTitle) && !string.IsNullOrWhiteSpace(parsedTitle)
				? parsedTitle
				: statusCode.Title;
			detail = TryGetStringPropertyIgnoreCase(root, "detail", out string? parsedDetail) && !string.IsNullOrWhiteSpace(parsedDetail)
				? parsedDetail
				: statusCode.Detail;
			errors = GetErrors(root);
			return true;
		}
		catch
		{
			return false;
		}
#pragma warning restore CA1031 // Do not catch general exception types
	}

	private static Result CreateDefaultFailure(string message) =>
		Result
			.Failure()
			.WithTitle(message)
			.WithDetail(HttpStatusCode.BadRequest.Detail);

	private static bool TryGetJsonPayload(string message, out string payload)
	{
		ReadOnlySpan<char> trimmed = message.AsSpan().Trim();
		if (trimmed.Length == 0)
		{
			payload = string.Empty;
			return false;
		}

		char first = trimmed[0];
		if (first is '{' or '[')
		{
			payload = trimmed.ToString();
			return true;
		}

		for (int i = 0; i < message.Length; i++)
		{
			char current = message[i];
			if (current is not '{' and not '[')
			{
				continue;
			}

			if (TryExtractBalancedJsonSegment(message, i, out payload))
			{
				return true;
			}
		}

		payload = string.Empty;
		return false;
	}

	private static bool TryExtractBalancedJsonSegment(string message, int startIndex, out string payload)
	{
		payload = string.Empty;
		if (startIndex < 0 || startIndex >= message.Length)
		{
			return false;
		}

		var delimiters = new Stack<char>();
		bool inString = false;
		bool isEscaped = false;

		for (int i = startIndex; i < message.Length; i++)
		{
			char current = message[i];

			if (inString)
			{
				if (isEscaped)
				{
					isEscaped = false;
					continue;
				}

				if (current == '\\')
				{
					isEscaped = true;
					continue;
				}

				if (current == '"')
				{
					inString = false;
				}

				continue;
			}

			if (current == '"')
			{
				inString = true;
				continue;
			}

			if (current is '{' or '[')
			{
				delimiters.Push(current);
				continue;
			}

			if (current is '}' or ']')
			{
				if (delimiters.Count == 0)
				{
					return false;
				}

				char opening = delimiters.Pop();
				if ((current == '}' && opening != '{') || (current == ']' && opening != '['))
				{
					return false;
				}

				if (delimiters.Count == 0)
				{
					payload = message[startIndex..(i + 1)];
					return true;
				}
			}
		}

		return false;
	}

	private static bool TryGetStatusCode(JsonElement root, out HttpStatusCode statusCode)
	{
		statusCode = HttpStatusCode.BadRequest;
		if (!TryGetPropertyIgnoreCase(root, "status", out JsonElement statusElement))
		{
			return false;
		}

		if (statusElement.ValueKind == JsonValueKind.Number && statusElement.TryGetInt32(out int statusValue)
			&& Enum.IsDefined(typeof(HttpStatusCode), statusValue))
		{
			statusCode = (HttpStatusCode)statusValue;
			return true;
		}

		return false;
	}

	private static bool TryGetStringPropertyIgnoreCase(JsonElement root, string name, out string? value)
	{
		value = null;
		if (!TryGetPropertyIgnoreCase(root, name, out JsonElement element) || element.ValueKind != JsonValueKind.String)
		{
			return false;
		}

		value = element.GetString();
		return true;
	}

	private static ElementCollection GetErrors(JsonElement root)
	{
		if (!TryGetPropertyIgnoreCase(root, "errors", out JsonElement errorsElement) || errorsElement.ValueKind != JsonValueKind.Object)
		{
			return ElementCollection.Empty;
		}

		var entries = new List<ElementEntry>();
		foreach (JsonProperty property in errorsElement.EnumerateObject())
		{
			if (string.IsNullOrWhiteSpace(property.Name))
			{
				continue;
			}

			if (property.Value.ValueKind == JsonValueKind.String)
			{
				string? value = property.Value.GetString();
				if (!string.IsNullOrWhiteSpace(value))
				{
					entries.Add(new ElementEntry(property.Name, value));
				}
				continue;
			}

			if (property.Value.ValueKind != JsonValueKind.Array)
			{
				continue;
			}

			List<string>? values = null;
			foreach (JsonElement item in property.Value.EnumerateArray())
			{
				if (item.ValueKind != JsonValueKind.String)
				{
					continue;
				}

				string? itemValue = item.GetString();
				if (string.IsNullOrWhiteSpace(itemValue))
				{
					continue;
				}

				values ??= [];
				values.Add(itemValue);
			}

			if (values is { Count: > 0 })
			{
				entries.Add(new ElementEntry(property.Name, values.ToArray()));
			}
		}

		return entries.Count == 0 ? ElementCollection.Empty : ElementCollection.With(entries);
	}

	private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
	{
		if (obj.TryGetProperty(name, out value))
		{
			return true;
		}

		foreach (JsonProperty property in obj.EnumerateObject())
		{
			if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
			{
				value = property.Value;
				return true;
			}
		}

		value = default;
		return false;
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
		if (int.TryParse(statusCodeSpan, out int statusValue) && Enum.IsDefined(typeof(HttpStatusCode), statusValue))
		{
			statusCode = (HttpStatusCode)statusValue;
			return true;
		}

		return false;
	}
}
