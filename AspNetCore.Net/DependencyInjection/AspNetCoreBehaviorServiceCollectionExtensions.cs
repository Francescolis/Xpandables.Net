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
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXValidationBehavior<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>, IRequiresValidation
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddScoped<ICompositeValidator<TRequest>, CompositeValidator<TRequest>>();
		services.TryAddEnumerable(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest, TResponse>, ValidationBehavior<TRequest, TResponse>>());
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
}
