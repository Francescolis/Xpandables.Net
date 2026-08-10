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
		Result result = await ApplyValidationAsync(validators, context.HttpContext.RequestAborted)
			.ConfigureAwait(false);

		if (!result.IsSuccess)
		{
			return result;
		}

		return await nextDelegate(context).ConfigureAwait(false);
	}

	private static async Task<Result> ApplyValidationAsync(
		List<ValidatorDescriptor> validators,
		CancellationToken cancellationToken)
	{
		var failureResult = Result.Failure();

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

				var failure = validationResults.ToResult();
				failureResult = failureResult.Merge(failure);

			}
			catch (ValidationException validationException)
			{
				failureResult = failureResult.Merge(validationException.ToResult());
			}
			catch (ResultException executionException)
			{
				failureResult = failureResult.Merge(executionException.Result);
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

		// A merged failure can carry a title, detail or status without any per-member errors — a
		// ResultException caught above is the common case. Treating an empty Errors collection as
		// success discarded that and let the endpoint run as though validation had passed.
		return failureResult.Errors.Count == 0
			? Result.Success()
			: failureResult;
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
			IValidator? validator = provider.TryGetValidator(argument.ParameterType);
			if (validator is not null)
			{
				validators.Add(new ValidatorDescriptor
				{
					ArgumentIndex = argument.Index,
					ArgumentType = argument.ParameterType,
					Argument = argument.Parameter,
					Validator = validator
				});
			}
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
