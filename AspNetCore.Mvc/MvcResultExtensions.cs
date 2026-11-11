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
using System.Net;
using System.Results;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// The MVC side of the <see cref="Result"/> integration: model state and action results (Xpandables.AspNetCore.Mvc).
/// </summary>
public static class MvcResultExtensions
{
	/// <summary>
	/// Converts the specified model state to a failed result carrying its errors.
	/// </summary>
	/// <remarks>Each key with errors becomes one entry, in the model state's order. MVC's model level (the empty key) and
	/// System.Text.Json's root (<c>$</c>) share <see cref="ValidationResultExtensions.ObjectLevelKey"/>; a JSON path
	/// (<c>$.items[0].id</c>) stays as it is. An error without a message — a binding exception — or with a blank one gets
	/// MVC's own text, never the exception's message. Outside development, the message of an error an input formatter
	/// added (under a System.Text.Json path key — <c>$</c>, <c>$.name</c>, <c>$[0]</c> — the parser's text, with CLR types
	/// and positions) is the status detail, as the minimal API path answers a binding failure. The gate recognizes
	/// System.Text.Json's path keys only: an error under any other key (<c>$top</c>) keeps its message.</remarks>
	/// <param name="modelState">The model state. Cannot be null.</param>
	/// <param name="statusCode">The status of the result. The default is 400.</param>
	/// <param name="isDevelopment">Whether the input formatters' messages are kept (development).</param>
	/// <returns>A failed result with the model state's errors.</returns>
	public static Result ToResult(
		this ModelStateDictionary modelState,
		HttpStatusCode statusCode = HttpStatusCode.BadRequest,
		bool isDevelopment = false)
	{
		ArgumentNullException.ThrowIfNull(modelState);
		return ToResult(modelState, statusCode, isDevelopment ? null : statusCode.Detail);
	}

	/// <summary>The answer to an invalid model: a 400 carrying the model state as a failed result, which
	/// <see cref="Mvc.Filters.ControllerResultFilter"/> writes as problem details; the formatters' messages gated by the
	/// environment of the request, with its registered status texts.</summary>
	internal static BadRequestObjectResult ToBadRequestResult(this ModelStateDictionary modelState, HttpContext context) =>
		new(ToResult(
			modelState,
			HttpStatusCode.BadRequest,
			HttpResultContext.IsDevelopment(context) ? null : HttpResultContext.StatusCodeExtension(context).GetDetail(HttpStatusCode.BadRequest)));

	/// <summary>Whether <paramref name="key"/> is a System.Text.Json path: the root (<c>$</c>), a property
	/// (<c>$.name</c>) or an index (<c>$[0]</c>); a binder key such as <c>$top</c> is not.</summary>
	private static bool IsJsonPath(string key) =>
		key == "$" || key.StartsWith("$.", StringComparison.Ordinal) || key.StartsWith("$[", StringComparison.Ordinal);

	/// <summary>The failure of <paramref name="modelState"/>; the message of an error under a JSON-path key is
	/// <paramref name="formatterMessage"/> unless it is <see langword="null"/> (development).</summary>
	private static Result ToResult(ModelStateDictionary modelState, HttpStatusCode statusCode, string? formatterMessage)
	{
		Result result = Result.Failure(statusCode);
		foreach (KeyValuePair<string, ModelStateEntry> pair in modelState)
		{
			ModelErrorCollection errors = pair.Value.Errors;
			if (errors.Count == 0)
			{
				continue;
			}

			// An input formatter keys its errors by JSON path ($, $.items[0].id, $[0]): their messages are the parser's.
			bool fromFormatter = formatterMessage is not null && IsJsonPath(pair.Key);
			string[] messages = new string[errors.Count];
			for (int index = 0; index < messages.Length; index++)
			{
				// A blank message would be dropped from the problem details, the error with it.
				string message = errors[index].ErrorMessage;
				messages[index] = fromFormatter
					? formatterMessage!
					: string.IsNullOrWhiteSpace(message) ? DefaultErrorMessage : message;
			}

			// The model level and the JSON root share a key: the collection merges their messages.
			result.Errors.Add(new ElementEntry(pair.Key.Length == 0 ? ValidationResultExtensions.ObjectLevelKey : pair.Key, messages));
		}

		return result;
	}

	/// <summary>The message MVC gives a model error without one (its <c>SerializableError_DefaultError</c>).</summary>
	private const string DefaultErrorMessage = "The input was not valid.";


	/// <summary>
	/// Converts the current operation result's errors to a new ModelStateDictionary instance.
	/// </summary>
	/// <param name="result">The result whose errors are copied.</param>
	/// <param name="isDevelopment">Indicates whether the application is running in a development environment.</param>
	/// <remarks>Use this method to integrate operation result errors with ASP.NET Core model
	/// validation workflows, such as displaying validation messages in views or APIs. The
	/// <see cref="ValidationResultExtensions.ObjectLevelKey"/> errors go under the empty key, MVC's model level.</remarks>
	/// <returns>A ModelStateDictionary containing the non-blank error messages of the result, each under its key, and, when
	/// <paramref name="isDevelopment"/> is <see langword="true"/>, the result's exception under <c>exception</c>. The
	/// dictionary is empty if there are no errors.</returns>
	public static ModelStateDictionary ToModelStateDictionary(this Result result, bool isDevelopment = false)
	{
		ArgumentNullException.ThrowIfNull(result);
		ModelStateDictionary modelStateDictionary = new();

		foreach (ElementEntry entry in result.Errors)
		{
			foreach (string? value in entry.Values)
			{
				if (string.IsNullOrWhiteSpace(value))
				{
					continue;
				}

				modelStateDictionary.AddModelError(
					entry.Key == ValidationResultExtensions.ObjectLevelKey ? string.Empty : entry.Key,
					value);
			}
		}

		if (isDevelopment && result.Exception is not null)
		{
			modelStateDictionary.AddModelError("exception", result.Exception.ToString());
		}

		return modelStateDictionary;
	}


	/// <summary>
	/// Creates an <see cref="IActionResult"/> that represents the current operation result, including its status
	/// code and content.
	/// </summary>
	/// <returns>An <see cref="ObjectResult"/> carrying the result and its status:
	/// <see cref="Mvc.Filters.ControllerResultFilter"/> (registered by <c>AddXControllerResultMvcOptions()</c>) writes it as
	/// its value or as problem details; without the filter, the result itself is serialized.</returns>
	public static IActionResult ToActionResult(this Result result)
	{
		ArgumentNullException.ThrowIfNull(result);
		return new ObjectResult(result)
		{
			StatusCode = (int)result.StatusCode
		};
	}


	/// <summary>
	/// Retrieves the configured Mvc <see cref="JsonSerializerOptions"/> for the current request context.
	/// </summary>
	/// <param name="context">The current HTTP context.</param>
	/// <remarks>Use this method to obtain the serialization options applied to JSON operations within
	/// the current request scope. The returned options reflect any customizations made via dependency injection or
	/// application configuration.</remarks>
	/// <returns>The Mvc <see cref="JsonSerializerOptions"/> instance associated with the current request.</returns>
	public static JsonSerializerOptions GetMvcJsonSerializerOptions(this HttpContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		IOptions<Mvc.JsonOptions> optionsProvider = context.RequestServices.GetRequiredService<IOptions<Mvc.JsonOptions>>();
		return optionsProvider.Value.JsonSerializerOptions;
	}

}
