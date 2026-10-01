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
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Handlers;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Closed, Native AOT safe registrations of the AspNetCore.Net pipeline behaviors. The generated
/// <c>AddX{Assembly}Handlers(services, HandlerBehaviors.Validation | HandlerBehaviors.DataUnitOfWork)</c> calls them for
/// each request implementing <see cref="IRequiresValidation"/> / <see cref="IRequiresDataUnitOfWork"/>; they can also be
/// called directly.
/// </summary>
public static class AspNetCoreBehaviorServiceCollectionExtensions
{
	/// <summary>Adds the validation behavior, and the composite validator it uses, for <typeparamref name="TRequest"/>.</summary>
	/// <remarks>The composite runs every validator registered for the request (<c>AddXValidator&lt;TRequest, TValidator&gt;()</c>);
	/// resolving the behavior throws <see cref="InvalidOperationException"/> when none is registered.</remarks>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXValidationBehavior<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>, IRequiresValidation
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddScoped(CompositeValidatorOf<TRequest>);
		services.TryAddEnumerable(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest, TResponse>, ValidationBehavior<TRequest, TResponse>>());
		return services;
	}

	/// <summary>Adds the validation behavior, and the composite validator it uses, for a request without a response.</summary>
	/// <remarks>The composite runs every validator registered for the request; resolving the behavior throws
	/// <see cref="InvalidOperationException"/> when none is registered.</remarks>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXValidationBehavior<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TRequest>(this IServiceCollection services)
		where TRequest : class, IRequest, IRequiresValidation
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddScoped(CompositeValidatorOf<TRequest>);
		services.TryAddEnumerable(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest>, ValidationBehavior<TRequest>>());
		return services;
	}

	/// <summary>Adds the validation behavior, and the composite validator it uses, for a stream request.</summary>
	/// <remarks>The composite runs every validator registered for the request; resolving the behavior throws
	/// <see cref="InvalidOperationException"/> when none is registered.</remarks>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The stream item type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXStreamValidationBehavior<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IStreamRequest<TResponse>, IRequiresValidation
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddScoped(CompositeValidatorOf<TRequest>);
		services.TryAddEnumerable(ServiceDescriptor.Scoped<IStreamPipelineBehavior<TRequest, TResponse>, StreamValidationBehavior<TRequest, TResponse>>());
		return services;
	}

	/// <summary>Adds the validation behavior, and the composite validator it uses, for a paged stream request.</summary>
	/// <remarks>The composite runs every validator registered for the request; resolving the behavior throws
	/// <see cref="InvalidOperationException"/> when none is registered.</remarks>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXStreamPagedValidationBehavior<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IStreamPagedRequest<TResponse>, IRequiresValidation
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddScoped(CompositeValidatorOf<TRequest>);
		services.TryAddEnumerable(ServiceDescriptor.Scoped<IStreamPagedPipelineBehavior<TRequest, TResponse>, PagedValidationBehavior<TRequest, TResponse>>());
		return services;
	}

	/// <summary>Adds the unit-of-work behavior for <typeparamref name="TRequest"/>.</summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXDataUnitOfWorkBehavior<TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>, IRequiresDataUnitOfWork
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddEnumerable(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest, TResponse>, DataUnitOfWorkBehavior<TRequest, TResponse>>());
		return services;
	}

	/// <summary>Adds the unit-of-work behavior for a request without a response.</summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXDataUnitOfWorkBehavior<TRequest>(this IServiceCollection services)
		where TRequest : class, IRequest, IRequiresDataUnitOfWork
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddEnumerable(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest>, DataUnitOfWorkBehavior<TRequest>>());
		return services;
	}

	// The validators registered for the request, by the same rule as the endpoint validator: every one of them (the
	// built-in DataAnnotations validator dropped when a specific one exists), and none is a configuration error.
	private static ICompositeValidator<TRequest> CompositeValidatorOf<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TRequest>(IServiceProvider provider)
		where TRequest : class, IRequiresValidation
	{
		IValidator validator = new ValidatorResolver<TRequest>().Resolve(provider)
			?? throw new InvalidOperationException(ValidatorRegistration.Missing(typeof(TRequest)));

		return validator as ICompositeValidator<TRequest> ?? new CompositeValidator<TRequest>([(IValidator<TRequest>)validator]);
	}
}
