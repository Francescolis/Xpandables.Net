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
namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// Combines the validators registered for a type into the single validator the provider and the factory return.
/// </summary>
internal static class ValidatorComposition
{
	/// <summary>
	/// Returns <see langword="null"/> when there is no validator, the validator itself when there is one, and a
	/// <see cref="CompositeValidator{TArgument}"/> running all of them, in <see cref="IValidator.Order"/>, otherwise.
	/// </summary>
	internal static IValidator<TArgument>? Compose<[Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.AllProperties)] TArgument>(
		IEnumerable<IValidator<TArgument>> validators)
		where TArgument : class, IRequiresValidation
	{
		IValidator<TArgument>[] all = [.. validators];

		return all.Length switch
		{
			0 => null,
			1 => all[0],
			_ => new CompositeValidator<TArgument>(all)
		};
	}

	internal static string NoValidatorMessage(Type type) =>
		$"No validator is registered for '{type.FullName}', which implements {nameof(IRequiresValidation)}. " +
		"Register one (IValidator<T>), or call AddXValidators(...) to register the DataAnnotations validator for the " +
		"types of the scanned assemblies. In a trimmed or ahead-of-time compiled application, register the " +
		"validators explicitly: assembly scanning is not available there.";
}
