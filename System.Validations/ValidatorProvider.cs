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
/// Finds the validator of a type that requires validation: every validator registered for it, composed in a
/// <see cref="CompositeValidator{TArgument}"/> when there are several, resolved from the caller's scope.
/// </summary>
/// <remarks>Registered scoped by <c>AddXValidatorProvider()</c>: the validators and their dependencies come from the
/// request scope. The lookup by type goes through the registered <see cref="IValidatorResolver"/>s, indexed once.</remarks>
/// <param name="services">The caller's (scoped) service provider.</param>
/// <param name="resolvers">The registered resolvers, by validated type.</param>
internal sealed class ValidatorProvider(IServiceProvider services, ValidatorResolverMap resolvers) : IValidatorProvider
{
	/// <inheritdoc/>
	public IValidator? TryGetValidator(Type type)
	{
		ArgumentNullException.ThrowIfNull(type);

		if (!typeof(IRequiresValidation).IsAssignableFrom(type))
		{
			throw new ArgumentException($"The type '{type.FullName}' must implement '{nameof(IRequiresValidation)}'.", nameof(type));
		}

		return resolvers.TryGet(type, out IValidatorResolver? resolver) ? resolver.Resolve(services) : null;
	}

	/// <inheritdoc/>
	public IValidator? TryGetValidator<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TArgument>()
		where TArgument : class, IRequiresValidation =>
		// The same registrations as the lookup by type: a validator registered without its resolver is found by neither.
		resolvers.TryGet(typeof(TArgument), out IValidatorResolver? resolver) ? resolver.Resolve(services) : null;
}
