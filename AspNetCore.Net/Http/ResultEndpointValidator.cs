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
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Results;
using System.Text.Json;

using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Provides endpoint argument validation for minimal API endpoints using the specified validator provider.
/// </summary>
/// <remarks>Every <see cref="IRequiresValidation"/> argument is validated before the endpoint runs, with the validator
/// the provider returns for its type; an argument without one throws <see cref="InvalidOperationException"/>. The
/// failures of every argument are merged, and a failure stops the endpoint: it is returned as a complete response that
/// writes the problem details, whatever the order of the endpoint filters.</remarks>
/// <param name="validatorProvider">The provider used to retrieve validators for endpoint arguments requiring validation.</param>
public sealed class ResultEndpointValidator(IValidatorProvider validatorProvider) : IResultEndpointValidator
{
	/// <inheritdoc/>
	public ValueTask<object?> ValidateAsync(
		EndpointFilterInvocationContext context,
		EndpointFilterDelegate nextDelegate)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(nextDelegate);

		// The usual endpoint has one argument to validate, or none: found without collecting anything.
		IList<object?> values = context.Arguments;
		int first = -1;
		int count = 0;
		for (int index = 0; index < values.Count; index++)
		{
			if (values[index] is IRequiresValidation)
			{
				first = count++ == 0 ? index : first;
			}
		}

		// Nothing to validate: the endpoint's own task, without a state machine of this filter.
		return count == 0 ? nextDelegate(context) : ValidateCoreAsync(context, nextDelegate, first, count);
	}

	private async ValueTask<object?> ValidateCoreAsync(
		EndpointFilterInvocationContext context,
		EndpointFilterDelegate nextDelegate,
		int first,
		int count)
	{
		IList<object?> values = context.Arguments;

		// The validators receive RequestAborted, so a validator that queries a database stops once the client has
		// gone away. Every validator is resolved before any runs: a missing one fails before a validation has run.
		Result? failure;
		if (count == 1)
		{
			var argument = (IRequiresValidation)values[first]!;
			Type argumentType = argument.GetType();
			ValidatorDescriptor descriptor = new()
			{
				ArgumentIndex = first,
				ArgumentType = argumentType,
				Argument = argument,
				Validator = validatorProvider.GetRequiredValidator(argumentType),
			};
			failure = await ApplyValidationAsync(descriptor, null, context.HttpContext).ConfigureAwait(false);
		}
		else
		{
			List<ValidatorDescriptor> validators = GetAppropriateValidators(GetArgumentDescriptors(context), validatorProvider);
			failure = null;
			foreach (ValidatorDescriptor descriptor in validators)
			{
				failure = await ApplyValidationAsync(descriptor, failure, context.HttpContext).ConfigureAwait(false);
			}
		}

		if (failure is not null)
		{
			// A complete response rather than a Result: the validation filter may be outside the result
			// filter, which then never sees it, and a bare Result would be serialized as is with status 200.
			return new ResultFailureHttpResult(failure);
		}

		return await nextDelegate(context).ConfigureAwait(false);
	}

	/// <summary>
	/// Runs one validator and returns the failures so far merged with its own, or <paramref name="failure"/> when the
	/// argument is valid.
	/// </summary>
	/// <remarks>Any validation result, and any validation or result exception, is a failure — whether or not it
	/// names a member; the first status other than 400 is kept (a <see cref="ResultException"/> carrying 409 stays
	/// 409 whatever its position), with the title and detail of the failure that set it, and every failure adds its
	/// errors. A failure can carry a title, detail or status without any per-member errors — a ResultException, or an
	/// IValidatableObject result that names no member: any failure stops the endpoint, whatever its Errors count.</remarks>
	private static async ValueTask<Result?> ApplyValidationAsync(
		ValidatorDescriptor descriptor,
		Result? failure,
		HttpContext httpContext)
	{
		try
		{
			CancellationToken cancellationToken = httpContext.RequestAborted;
			cancellationToken.ThrowIfCancellationRequested();

			IReadOnlyCollection<ValidationResult> validationResults = await descriptor.Validator
				.ValidateAsync(descriptor.Argument, cancellationToken)
				.ConfigureAwait(false);

			return validationResults.Count == 0
				? failure
				: Combine(failure, WithStatusTexts(validationResults.ToResult(HttpResultContext.NamingPolicy(httpContext)), httpContext));
		}
		catch (ValidationException validationException)
		{
			return Combine(failure, WithStatusTexts(validationException.ToResult(HttpResultContext.NamingPolicy(httpContext)), httpContext));
		}
		catch (ResultException executionException)
		{
			return Combine(failure, executionException.Result);
		}
		catch (OperationCanceledException)
		{
			// Cancellation is not a validation failure. The general handler below would wrap it in
			// InvalidOperationException, turning an aborted request into a 500.
			throw;
		}
		catch (Exception exception)
		{
			throw new InvalidOperationException(
				$"An error occurred while validating the argument " +
				$"'{descriptor.ArgumentType.Name}' at index '{descriptor.ArgumentIndex}'.",
				exception);
		}
	}

	/// <summary>Merges <paramref name="failure"/> into the failures so far: errors, headers and extensions accumulate;
	/// the status is the first one other than 400 — the generic status of a rule gives way to a validator's specific
	/// 403, 404 or 409 — and the title and detail are those of the failure that set it (or the status texts).</summary>
	private static Result Combine(Result? current, Result failure)
	{
		if (current is null)
		{
			return failure;
		}

		Result owner = current.StatusCode == HttpStatusCode.BadRequest && failure.StatusCode != HttpStatusCode.BadRequest
			? failure
			: current;
		Result merged = current.Merge(failure);

		// The merged result is the combined one's: its collections are taken through the flags, created on neither.
		Result combined = Result.Failure(owner.StatusCode);
		if (merged.HasErrors)
		{
			combined = combined.WithErrors(merged.Errors);
		}

		if (merged.HasHeaders)
		{
			combined = combined.WithHeaders(merged.Headers);
		}

		if (merged.HasExtensions)
		{
			combined = combined.WithExtensions(merged.Extensions);
		}

		if (!string.IsNullOrEmpty(owner.Title))
		{
			combined = combined.WithTitle(owner.Title);
		}

		if (!string.IsNullOrEmpty(owner.Detail))
		{
			combined = combined.WithDetail(owner.Detail);
		}

		return merged.Exception is { } exception ? combined.WithException(exception) : combined;
	}

	/// <summary>The title and detail of a validation failure: the registered status texts
	/// (<see cref="IHttpStatusCodeExtension"/>) of its status, as a <see cref="ValidationException"/> thrown by the endpoint
	/// gets them, instead of the fixed English texts of the conversion.</summary>
	private static Result WithStatusTexts(Result result, HttpContext httpContext)
	{
		IHttpStatusCodeExtension texts = HttpResultContext.StatusCodeExtension(httpContext);
		return result
			.WithTitle(texts.GetTitle(result.StatusCode))
			.WithDetail(texts.GetDetail(result.StatusCode));
	}

	private static List<ArgumentDescriptor> GetArgumentDescriptors(EndpointFilterInvocationContext context)
	{
		List<ArgumentDescriptor> arguments = [];
		int index = 0;

		foreach (object? arg in context.Arguments)
		{
			if (arg is IRequiresValidation parameter)
			{
				arguments.Add(new ArgumentDescriptor
				{
					Index = index,
					Parameter = parameter,
					ParameterType = parameter.GetType()
				});
			}
			index++;
		}

		return arguments;
	}

	private static List<ValidatorDescriptor> GetAppropriateValidators(
		List<ArgumentDescriptor> arguments, IValidatorProvider provider)
	{
		List<ValidatorDescriptor> validators = new(arguments.Count);

		foreach (ArgumentDescriptor argument in arguments)
		{
			// An argument that requires validation and has no validator is a configuration error, not an argument
			// to skip: in a trimmed or AOT application no validator is registered by scanning, and skipping would run
			// the endpoint unvalidated.
			IValidator validator = provider.GetRequiredValidator(argument.ParameterType);

			validators.Add(new ValidatorDescriptor
			{
				ArgumentIndex = argument.Index,
				ArgumentType = argument.ParameterType,
				Argument = argument.Parameter,
				Validator = validator
			});
		}

		return validators;
	}
}

internal readonly record struct ArgumentDescriptor
{
	public readonly required int Index { get; init; }
	public readonly required IRequiresValidation Parameter { get; init; }
	public readonly required Type ParameterType { get; init; }
}

internal readonly record struct ValidatorDescriptor
{
	public readonly required int ArgumentIndex { get; init; }
	public readonly required Type ArgumentType { get; init; }
	public readonly required IRequiresValidation Argument { get; init; }
	public readonly required IValidator Validator { get; init; }
}
