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

using Microsoft.AspNetCore.Http;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Provides endpoint argument validation for minimal API endpoints using the specified validator provider.
/// </summary>
/// <remarks>This class is intended for use with minimal API endpoints that require automatic validation of
/// arguments implementing the validation interface. Validation failures are returned as execution results, allowing
/// endpoints to handle errors consistently. The validator provider determines which validators are applied to each
/// argument type.</remarks>
/// <param name="validatorProvider">The provider used to retrieve validators for endpoint arguments requiring validation.</param>
public sealed class ResultEndpointValidator(IValidatorProvider validatorProvider) : IResultEndpointValidator
{
	/// <inheritdoc/>
	public async ValueTask<object?> ValidateAsync(
		EndpointFilterInvocationContext context,
		EndpointFilterDelegate nextDelegate)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(nextDelegate);

		List<ArgumentDescriptor> arguments = GetArgumentDescriptors(context);

		if (arguments.Count == 0)
		{
			return await nextDelegate(context).ConfigureAwait(false);
		}

		List<ValidatorDescriptor> validators = GetAppropriateValidators(arguments, validatorProvider);

		// RequestAborted was available all along but never reached the validators, so a validator that
		// queried a database kept running after the client had gone away.
		Result? failure = await ApplyValidationAsync(validators, context.HttpContext.RequestAborted)
			.ConfigureAwait(false);

		if (failure is not null)
		{
			// A complete response rather than a Result: the validation filter may be outside the result
			// filter, which then never sees it, and a bare Result was serialized as is with status 200.
			return new ResultFailureHttpResult(failure);
		}

		return await nextDelegate(context).ConfigureAwait(false);
	}

	/// <summary>
	/// Runs the validators and returns the merged failure, or <see langword="null"/> when every argument is valid.
	/// </summary>
	/// <remarks>Any validation result, and any validation or result exception, is a failure — whether or not it
	/// names a member; the first status other than 400 is kept (a <see cref="ResultException"/> carrying 409 stays
	/// 409 whatever its position), with the title and detail of the failure that set it, and every failure adds its
	/// errors.</remarks>
	private static async Task<Result?> ApplyValidationAsync(
		List<ValidatorDescriptor> validators,
		CancellationToken cancellationToken)
	{
		Result? failureResult = null;

		foreach (ValidatorDescriptor descriptor in validators)
		{
			try
			{
				cancellationToken.ThrowIfCancellationRequested();

				IReadOnlyCollection<ValidationResult> validationResults = await descriptor.Validator
					.ValidateAsync(descriptor.Argument, cancellationToken)
					.ConfigureAwait(false);

				if (validationResults.Count == 0)
				{
					continue;
				}

				failureResult = Combine(failureResult, validationResults.ToResult());

			}
			catch (ValidationException validationException)
			{
				failureResult = Combine(failureResult, validationException.ToResult());
			}
			catch (ResultException executionException)
			{
				failureResult = Combine(failureResult, executionException.Result);
			}
			catch (OperationCanceledException)
			{
				// Cancellation is not a validation failure. The general handler below wrapped it in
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

		// A failure can carry a title, detail or status without any per-member errors — a ResultException,
		// or an IValidatableObject result that names no member. It used to be judged by its Errors count,
		// so such a failure let the endpoint run as though validation had passed.
		return failureResult;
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

		Result combined = Result
			.Failure(owner.StatusCode)
			.WithErrors(merged.Errors)
			.WithHeaders(merged.Headers)
			.WithExtensions(merged.Extensions);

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
			// An argument that requires validation and has no validator is a configuration error. It used to be
			// skipped, so the endpoint ran unvalidated — the usual outcome in a trimmed or AOT application, where
			// the DataAnnotations validator cannot be registered by scanning.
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
