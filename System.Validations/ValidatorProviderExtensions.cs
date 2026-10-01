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

/// <summary>Extensions of <see cref="IValidatorProvider"/>.</summary>
public static class ValidatorProviderExtensions
{
	/// <summary>Returns the validator of <paramref name="type"/>, or throws when none is registered.</summary>
	/// <param name="provider">The validator provider.</param>
	/// <param name="type">A type implementing <see cref="IRequiresValidation"/>.</param>
	/// <returns>The validator of <paramref name="type"/> (every registered validator, composed).</returns>
	/// <exception cref="InvalidOperationException">No validator is registered for <paramref name="type"/>: a
	/// configuration error, named with the registration to add.</exception>
	public static IValidator GetRequiredValidator(this IValidatorProvider provider, Type type)
	{
		ArgumentNullException.ThrowIfNull(provider);
		ArgumentNullException.ThrowIfNull(type);

		return provider.TryGetValidator(type)
			?? throw new InvalidOperationException(ValidatorMessages.Missing(type));
	}
}
