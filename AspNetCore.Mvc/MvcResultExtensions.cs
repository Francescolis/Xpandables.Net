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
	/// Converts the specified model state to a result containing validation errors and an HTTP status code.
	/// </summary>
	/// <remarks>Only model state entries with one or more errors are included in the result. This
	/// method is typically used to translate model validation errors into a standardized error response.</remarks>
	/// <param name="modelState">The model state dictionary containing validation errors to include in the result. Cannot be null.</param>
	/// <param name="statusCode">The HTTP status code to associate with the result. The default is BadRequest (400).</param>
	/// <returns>A result representing a failure, populated with validation errors from the model state and the
	/// specified HTTP status code.</returns>
	public static Result ToResult(
		this ModelStateDictionary modelState,
		HttpStatusCode statusCode = HttpStatusCode.BadRequest)
	{
		ArgumentNullException.ThrowIfNull(modelState);

		return Result
			.Failure()
			.WithStatusCode(statusCode)
			.WithErrors(ElementCollection.With(
				[.. modelState
					.Keys
					.Where(key => modelState[key]!.Errors.Count > 0)
					.Select(key =>
						new ElementEntry(
							key,
							modelState[key]!.Errors.Select(error => error.ErrorMessage).ToArray()))]));
	}


	/// <summary>
	/// Converts the current operation result's errors to a new ModelStateDictionary instance.
	/// </summary>
	/// <param name="result"></param>
	/// <param name="isDevelopment">Indicates whether the application is running in a development environment.</param>
	/// <remarks>Use this method to integrate operation result errors with ASP.NET Core model
	/// validation workflows, such as displaying validation messages in views or APIs.</remarks>
	/// <returns>A ModelStateDictionary containing all errors from the operation result. Each error is added under its
	/// associated key. The dictionary will be empty if there are no errors.</returns>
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

				modelStateDictionary.AddModelError(entry.Key, value);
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
	/// <returns>An <see cref="ObjectResult"/> containing the operation result and its associated status code.</returns>
	public static IActionResult ToActionResult(this Result result)
	{
		ArgumentNullException.ThrowIfNull(result);
		// The switch this replaces had two identical arms and a first pattern that always matched,
		// since the parameter is already typed as Result.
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
