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
using System.Diagnostics.CodeAnalysis;

namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// Provides a validator that combines multiple validators and applies them to a single argument instance.
/// </summary>
/// <remarks>
/// <para>The composite validator executes each contained validator and aggregates all validation
/// results. This allows for modular validation logic by composing multiple validators.</para>
/// <para>The validators are sorted by <see cref="IValidator.Order"/> once, at construction, and their results are
/// concatenated in that order. By default, they are executed sequentially. Set <paramref name="enableParallelValidation"/>
/// to <see langword="true"/> for <see cref="ValidateAsync"/> to start every validator at once and await them together
/// (<see cref="Task.WhenAll(IEnumerable{Task})"/>); <see cref="Validate(TArgument)"/> stays sequential. Use parallel validation
/// only when validators are independent and thread-safe; their execution order is not defined in parallel mode.</para>
/// <para><see cref="Validate(TArgument)"/> and <see cref="ValidateAsync"/> throw <see cref="InvalidOperationException"/> when no
/// validator was given: a type that requires validation and has no validator is a configuration error.</para>
/// </remarks>
/// <typeparam name="TArgument">The type of the object to validate. Must be a reference type that implements <see cref="IRequiresValidation"/>.</typeparam>
/// <param name="validators">The collection of validators to apply to the argument instance. Cannot be null.</param>
/// <param name="enableParallelValidation">When <see langword="true"/>, <see cref="ValidateAsync"/> runs 
/// all validators concurrently. Defaults to <see langword="false"/> (sequential).</param>
public sealed class CompositeValidator<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TArgument>(
	IEnumerable<IValidator<TArgument>> validators,
	bool enableParallelValidation = false) :
	Validator<TArgument>, ICompositeValidator<TArgument>
	where TArgument : class, IRequiresValidation
{
	// Materialized once, in Order: neither the empty check nor the loops re-enumerate the registrations.
	private readonly IValidator<TArgument>[] _validators = validators is null
		? throw new ArgumentNullException(nameof(validators))
		: [.. validators.OrderBy(validator => validator.Order)];
	private readonly bool _enableParallelValidation = enableParallelValidation;

	/// <inheritdoc/>
	public override IReadOnlyCollection<ValidationResult> Validate(TArgument instance)
	{
		ArgumentNullException.ThrowIfNull(instance);
		ThrowIfNoValidator();

		var failureResult = new List<ValidationResult>();
		foreach (IValidator<TArgument> validator in _validators)
		{
			IReadOnlyCollection<ValidationResult> result = validator.Validate(instance);
			if (result.Count > 0)
			{
				failureResult.AddRange(result);
			}
		}

		return failureResult.Count == 0
			? Array.Empty<ValidationResult>()
			: failureResult;
	}

	/// <inheritdoc/>
	public override async ValueTask<IReadOnlyCollection<ValidationResult>> ValidateAsync(
		TArgument instance,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(instance);
		ThrowIfNoValidator();

		if (_enableParallelValidation)
		{
			return await ValidateParallelAsync(instance, cancellationToken).ConfigureAwait(false);
		}

		var failureResult = new List<ValidationResult>();

		foreach (IValidator<TArgument> validator in _validators)
		{
			// Checked between validators as well as inside them: a sequential chain should stop at
			// the next boundary rather than run every remaining validator after cancellation.
			cancellationToken.ThrowIfCancellationRequested();

			IReadOnlyCollection<ValidationResult> result = await validator
				.ValidateAsync(instance, cancellationToken)
				.ConfigureAwait(false);

			if (result.Count > 0)
			{
				failureResult.AddRange(result);
			}
		}

		return failureResult.Count == 0
			? Array.Empty<ValidationResult>()
			: failureResult;
	}

	private async ValueTask<IReadOnlyCollection<ValidationResult>> ValidateParallelAsync(
		TArgument instance,
		CancellationToken cancellationToken)
	{
		Task<IReadOnlyCollection<ValidationResult>>[] tasks = [.. _validators
			.Select(v => v.ValidateAsync(instance, cancellationToken).AsTask())];

		IReadOnlyCollection<ValidationResult>[] allResults =
			await Task.WhenAll(tasks).ConfigureAwait(false);

		var failureResults = allResults.Where(r => r.Count > 0).ToList();
		if (failureResults.Count == 0)
		{
			return Array.Empty<ValidationResult>();
		}

		var failure = new List<ValidationResult>();
		foreach (IReadOnlyCollection<ValidationResult>? failureResult in failureResults)
		{
			failure.AddRange(failureResult);
		}

		return failure;
	}

	/// <summary>A type that requires validation and has no validator is a configuration error, reported as such.</summary>
	/// <remarks>Reporting success instead would let every request through unvalidated without any sign.</remarks>
	private void ThrowIfNoValidator()
	{
		if (_validators.Length == 0)
		{
			throw new InvalidOperationException(ValidatorMessages.Missing(typeof(TArgument)));
		}
	}
}
