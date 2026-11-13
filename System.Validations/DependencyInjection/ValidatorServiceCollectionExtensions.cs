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
using System.Diagnostics.CodeAnalysis;

using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Registrations of the validators, Native AOT safe: closed types only. The generated
/// <c>AddX{Assembly}Validators()</c> calls <see cref="AddXValidator{TArgument, TValidator}(IServiceCollection, ServiceLifetime)"/> for every
/// validator of its assembly, the generated attribute validators included.
/// </summary>
public static class ValidatorServiceCollectionExtensions
{
	/// <summary>
	/// Registers <typeparamref name="TValidator"/> as an <see cref="IValidator{TArgument}"/> (transient), with the resolver
	/// the lookup by type uses, the <see cref="ICompositeValidator{TArgument}"/> and the default
	/// <see cref="IValidatorProvider"/>. Calling it again with the same types registers nothing more.
	/// </summary>
	/// <typeparam name="TArgument">The validated type.</typeparam>
	/// <typeparam name="TValidator">The validator type.</typeparam>
	/// <param name="services">The <see cref="IServiceCollection"/> to add the services to.</param>
	/// <param name="lifetime">The validator's lifetime (transient by default). An earlier registration of the pair is kept,
	/// so register yours before the generated registration to choose its lifetime.</param>
	/// <returns>The updated <see cref="IServiceCollection"/> instance.</returns>
	public static IServiceCollection AddXValidator<
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TArgument,
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TValidator>(this IServiceCollection services,
		ServiceLifetime lifetime = ServiceLifetime.Transient)
		where TArgument : class, IRequiresValidation
		where TValidator : class, IValidator<TArgument>
	{
		ArgumentNullException.ThrowIfNull(services);

		// The attribute validator of a type whose validator replaces it, registered first by another project.
		if (typeof(AttributeValidator<TArgument>).IsAssignableFrom(typeof(TValidator))
			&& services.Any(static descriptor => descriptor.ServiceType == typeof(AttributeValidationReplaced<TArgument>)))
		{
			return services;
		}

		// A validator a decorator wraps (Xpandables.Net's XTryDecorate) is kept under a DecoratedServiceKey, which
		// TryAddEnumerable does not see: registering it again would run it twice, once undecorated.
		if (!services.Any(static descriptor =>
			descriptor.ServiceType == typeof(IValidator<TArgument>)
			&& descriptor.IsKeyedService
			&& descriptor.ServiceKey?.GetType().FullName == "Microsoft.Extensions.DependencyInjection.DecoratedServiceKey"
			&& descriptor.KeyedImplementationType == typeof(TValidator)))
		{
			services.TryAddEnumerable(new ServiceDescriptor(typeof(IValidator<TArgument>), typeof(TValidator), lifetime));
		}

		services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidatorResolver, ValidatorResolver<TArgument>>());
		return services.AddXCompositeValidator<TArgument>().AddXValidatorProvider();
	}

	/// <summary>
	/// Registers <typeparamref name="TValidator"/>, a validator marked <see cref="ReplacesAttributeValidationAttribute"/>, as
	/// <see cref="AddXValidator{TArgument, TValidator}(IServiceCollection, ServiceLifetime)"/> does, in place of the
	/// generated attribute validator of <typeparamref name="TArgument"/>: the attribute validator registered before is
	/// removed, and one registered after is not added, so the order of the projects' <c>AddX{Assembly}Validators()</c>
	/// calls does not matter. The generated registration calls it for a marked validator.
	/// </summary>
	/// <typeparam name="TArgument">The validated type.</typeparam>
	/// <typeparam name="TValidator">The validator type.</typeparam>
	/// <param name="services">The <see cref="IServiceCollection"/> to add the services to.</param>
	/// <param name="lifetime">The validator's lifetime (transient by default).</param>
	/// <returns>The updated <see cref="IServiceCollection"/> instance.</returns>
	public static IServiceCollection AddXReplacingValidator<
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TArgument,
		[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TValidator>(this IServiceCollection services,
		ServiceLifetime lifetime = ServiceLifetime.Transient)
		where TArgument : class, IRequiresValidation
		where TValidator : class, IValidator<TArgument>
	{
		ArgumentNullException.ThrowIfNull(services);

		if (!services.Any(static descriptor => descriptor.ServiceType == typeof(AttributeValidationReplaced<TArgument>)))
		{
			services.Add(new ServiceDescriptor(typeof(AttributeValidationReplaced<TArgument>), AttributeValidationReplaced<TArgument>.Instance));
			for (int index = services.Count - 1; index >= 0; index--)
			{
				if (services[index] is { IsKeyedService: false } descriptor
					&& descriptor.ServiceType == typeof(IValidator<TArgument>)
					&& descriptor.ImplementationType is { } implementation
					&& typeof(AttributeValidator<TArgument>).IsAssignableFrom(implementation))
				{
					services.RemoveAt(index);
				}
			}
		}

		return services.AddXValidator<TArgument, TValidator>(lifetime);
	}

	/// <summary>The mark, in the service collection, that the attribute validator of <typeparamref name="TArgument"/> is replaced.</summary>
	private sealed class AttributeValidationReplaced<TArgument>
	{
		public static readonly AttributeValidationReplaced<TArgument> Instance = new();
	}

	/// <summary>
	/// Registers the <see cref="ICompositeValidator{TArgument}"/> of <typeparamref name="TArgument"/> (scoped): a
	/// <see cref="CompositeValidator{TArgument}"/> running every validator registered for the type, which throws when
	/// there is none. Registers nothing when one is already registered.
	/// </summary>
	/// <typeparam name="TArgument">The validated type.</typeparam>
	/// <param name="services">The <see cref="IServiceCollection"/> to add the services to.</param>
	/// <returns>The updated <see cref="IServiceCollection"/> instance.</returns>
	public static IServiceCollection AddXCompositeValidator<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TArgument>(
		this IServiceCollection services)
		where TArgument : class, IRequiresValidation
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddScoped<ICompositeValidator<TArgument>, CompositeValidator<TArgument>>();
		return services;
	}

	/// <summary>
	/// Registers <typeparamref name="TValidatorProvider"/> as the <see cref="IValidatorProvider"/> (scoped), replacing a
	/// provider registered earlier.
	/// </summary>
	/// <typeparam name="TValidatorProvider">The validator provider type.</typeparam>
	/// <param name="services">The <see cref="IServiceCollection"/> to add the services to.</param>
	/// <returns>The updated <see cref="IServiceCollection"/> instance.</returns>
	public static IServiceCollection AddXValidatorProvider<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TValidatorProvider>(
		this IServiceCollection services)
		where TValidatorProvider : class, IValidatorProvider
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddSingleton<ValidatorResolverMap>();
		services.Replace(new ServiceDescriptor(typeof(IValidatorProvider), typeof(TValidatorProvider), ServiceLifetime.Scoped));
		return services;
	}

	/// <summary>Registers <paramref name="provider"/> as the <see cref="IValidatorProvider"/> (singleton), replacing a
	/// provider registered earlier.</summary>
	/// <param name="services">The <see cref="IServiceCollection"/> to add the services to.</param>
	/// <param name="provider">The validator provider instance.</param>
	/// <returns>The updated <see cref="IServiceCollection"/> instance.</returns>
	public static IServiceCollection AddXValidatorProvider(this IServiceCollection services, IValidatorProvider provider)
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(provider);

		services.Replace(new ServiceDescriptor(typeof(IValidatorProvider), provider));
		return services;
	}

	/// <summary>Registers the default validator provider (scoped) unless a provider is registered.</summary>
	/// <param name="services">The <see cref="IServiceCollection"/> to add the services to.</param>
	/// <returns>The updated <see cref="IServiceCollection"/> instance.</returns>
	public static IServiceCollection AddXValidatorProvider(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddSingleton<ValidatorResolverMap>();
		services.TryAddScoped<IValidatorProvider, ValidatorProvider>();
		return services;
	}
}
