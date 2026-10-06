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
/// Provides a base implementation for validating objects that require validation using the specified argument type.
/// </summary>
/// <remarks>This class can be used as a base for custom validators that operate on objects implementing <see
/// cref="IRequiresValidation"/>. It supports both synchronous and asynchronous validation methods. A validator that
/// needs services takes them in its constructor (it is built by the container, in the caller's scope).</remarks>
/// <typeparam name="TArgument">The type of object to validate. Must be a reference type that implements <see cref="IRequiresValidation"/>.</typeparam>
public abstract class Validator<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TArgument> : IValidator<TArgument>
	where TArgument : class, IRequiresValidation
{
	/// <summary>
	/// Gets the order of the validator. Validators with lower order values are executed first.
	/// </summary>
	public virtual int Order => 0;

	/// <inheritdoc/>
	public abstract IReadOnlyCollection<ValidationResult> Validate(TArgument instance);

	/// <inheritdoc/>
	/// <remarks>Calls <see cref="Validate(TArgument)"/> and returns a completed task, unless the token is already
	/// cancelled.</remarks>
	public virtual ValueTask<IReadOnlyCollection<ValidationResult>> ValidateAsync(
		TArgument instance,
		CancellationToken cancellationToken = default) =>
		IValidator.ValidateSynchronously(this, instance, cancellationToken);
}
