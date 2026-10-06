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
/// Represents an interface that indicates a requirement for validation capabilities.
/// </summary>
/// <remarks>Implementing this interface suggests that the object supports or requires validation processes,
/// typically to ensure that its state or data meets certain criteria.</remarks>
#pragma warning disable CA1040 // Avoid empty interfaces
public interface IRequiresValidation;
#pragma warning restore CA1040 // Avoid empty interfaces

/// <summary>
/// Defines a contract for validating objects and returning validation results.
/// </summary>
/// <remarks>Implementations of this interface can be used to check whether an object meets specific validation
/// criteria. The interface provides both synchronous and asynchronous validation methods to support different usage
/// scenarios.</remarks>
public interface IValidator
{
	/// <summary>
	/// Gets the order in which this item is processed or applied.
	/// </summary>
	int Order { get; }

	/// <summary>
	/// Validates the specified object instance and returns a collection of validation results.
	/// </summary>
	/// <param name="instance">The object to validate. Cannot be null.</param>
	/// <returns>A read-only collection of <see cref="ValidationResult"/> objects that describe any validation errors. The
	/// collection is empty if the instance is valid.</returns>
	IReadOnlyCollection<ValidationResult> Validate(object instance);

	/// <summary>
	/// Asynchronously validates the specified object instance and returns a collection of validation results.
	/// </summary>
	/// <remarks>The default implementation throws <see cref="OperationCanceledException"/> when the token is already
	/// cancelled, then calls <see cref="Validate(object)"/> and returns a completed <see cref="ValueTask{TResult}"/>.
	/// <see cref="IValidator{TArgument}"/> implements it by casting the instance and calling its own typed
	/// <c>ValidateAsync</c>.</remarks>
	/// <param name="instance">The object to validate. Cannot be null.</param>
	/// <param name="cancellationToken">A token to observe while validating. Validators that reach a database or a
	/// remote service should honour it; purely in-memory ones may ignore it.</param>
	/// <returns>A value task that represents the asynchronous validation operation. The result contains a read-only collection
	/// of <see cref="ValidationResult"/> objects describing any validation errors. The collection is empty if the
	/// object is valid.</returns>
	ValueTask<IReadOnlyCollection<ValidationResult>> ValidateAsync(
		object instance,
		CancellationToken cancellationToken = default) =>
		ValidateSynchronously(this, instance, cancellationToken);

	/// <summary>The default asynchronous validation: <see cref="Validate(object)"/> as a completed task, unless the token
	/// is already cancelled.</summary>
	[SuppressMessage("Performance", "CA1849:Call async methods when in an async method", Justification = "The default asynchronous form of a validator with no asynchronous work: the synchronous validation is that work, and ValidateAsync would call back here.")]
	internal static ValueTask<IReadOnlyCollection<ValidationResult>> ValidateSynchronously(
		IValidator validator,
		object instance,
		CancellationToken cancellationToken)
	{
		cancellationToken.ThrowIfCancellationRequested();
		return new ValueTask<IReadOnlyCollection<ValidationResult>>(validator.Validate(instance));
	}
}

/// <summary>
/// Defines a contract for validating objects of a specified type and returning validation results.
/// </summary>
/// <remarks>Implementations of this interface provide both synchronous and asynchronous validation methods. The
/// interface is typically used to enforce business rules or data integrity constraints on objects before further
/// processing. Implementers should ensure that validation logic is thread-safe if the validator will be used
/// concurrently.</remarks>
/// <typeparam name="TArgument">The type of object to validate. Must be a reference type that implements <see cref="IRequiresValidation"/>.</typeparam>
public interface IValidator<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] in TArgument> : IValidator
	where TArgument : class, IRequiresValidation
{
	/// <summary>
	/// Validates the specified instance and returns a collection of validation results.
	/// </summary>
	/// <param name="instance">The object to validate. Cannot be null.</param>
	/// <returns>A read-only collection of <see cref="ValidationResult"/> objects that describe any validation errors. The
	/// collection is empty if the instance is valid.</returns>
	IReadOnlyCollection<ValidationResult> Validate(TArgument instance);

	[EditorBrowsable(EditorBrowsableState.Never)]
	IReadOnlyCollection<ValidationResult> IValidator.Validate(object instance) =>
		Validate((TArgument)instance);

	/// <summary>
	/// Asynchronously validates the specified argument and returns a collection of validation results.
	/// </summary>
	/// <param name="instance">The argument to validate. Cannot be null.</param>
	/// <param name="cancellationToken">A token to observe while validating.</param>
	/// <returns>A task that represents the asynchronous validation operation. The task result contains a read-only collection of
	/// <see cref="ValidationResult"/> objects describing any validation errors. The collection is empty if the argument
	/// is valid.</returns>
	ValueTask<IReadOnlyCollection<ValidationResult>> ValidateAsync(
		TArgument instance,
		CancellationToken cancellationToken = default);

	[EditorBrowsable(EditorBrowsableState.Never)]
	ValueTask<IReadOnlyCollection<ValidationResult>> IValidator.ValidateAsync(
		object instance,
		CancellationToken cancellationToken) =>
		ValidateAsync((TArgument)instance, cancellationToken);
}
