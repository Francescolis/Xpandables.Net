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
using Microsoft.Extensions.DependencyInjection;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;

namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// Provides a type-safe resolver for retrieving validators for a specific argument type that requires validation.
/// This is used to avoid reflection and improve performance when the argument type is known at compile time.
/// </summary>
/// <remarks>Use this class to obtain an <see cref="IValidator{TArgument}"/> instance from a service provider for
/// the specified argument type. This enables generic validation scenarios where the argument type is known at compile
/// time.</remarks>
/// <typeparam name="TArgument">The type of argument to be validated. Must be a reference type that implements <see cref="IRequiresValidation"/>.</typeparam>
public sealed class ValidatorResolver<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TArgument> : IValidatorResolver<TArgument>
	where TArgument : class, IRequiresValidation
{
	/// <inheritdoc/>
	public Type TargetType => typeof(TArgument);

	/// <inheritdoc/>
	public IValidator? Resolve(IServiceProvider serviceProvider)
	{
		ArgumentNullException.ThrowIfNull(serviceProvider);

		List<IValidator<TArgument>> validators = [.. serviceProvider.GetServices<IValidator<TArgument>>()];
		if (validators.Count > 1)
		{
			// The built-in validator is dropped when a specific validator is registered.
			validators.RemoveAll(static validator => validator is DefaultValidator<TArgument>);
		}

		// Every registered validator runs: several are composed.
		return validators.Count switch
		{
			0 => null,
			1 => validators[0],
			_ => new CompositeValidator<TArgument>(validators),
		};
	}
}
