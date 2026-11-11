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
using System.Events.IntegrationEvents;
using System.Handlers;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Closed, Native AOT safe registrations of the AspNetCore.Net pipeline behaviors. The generated
/// <c>AddX{Assembly}Handlers()</c> calls them for each request implementing <see cref="IRequiresValidation"/> /
/// <see cref="IRequiresDataUnitOfWork"/>; they can also be called directly.
/// </summary>
public static class AspNetCoreBehaviorServiceCollectionExtensions
{
	/// <summary>Adds the validation behavior, and the composite validator it uses, for <typeparamref name="TRequest"/>.</summary>
	/// <remarks>The composite runs every validator registered for the request (<c>AddXValidator&lt;TRequest, TValidator&gt;()</c>);
	/// validating a request without any throws <see cref="InvalidOperationException"/>.</remarks>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXValidationBehavior<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>, IRequiresValidation
	{
		ArgumentNullException.ThrowIfNull(services);

		services.AddXCompositeValidator<TRequest>();
		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest, TResponse>, ValidationBehavior<TRequest, TResponse>>());
		return services;
	}

	/// <summary>Adds the validation behavior, and the composite validator it uses, for a request without a response.</summary>
	/// <remarks>The composite runs every validator registered for the request; validating a request without any throws
	/// <see cref="InvalidOperationException"/>.</remarks>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXValidationBehavior<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TRequest>(this IServiceCollection services)
		where TRequest : class, IRequest, IRequiresValidation
	{
		ArgumentNullException.ThrowIfNull(services);

		services.AddXCompositeValidator<TRequest>();
		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest>, ValidationBehavior<TRequest>>());
		return services;
	}

	/// <summary>Adds the validation behavior, and the composite validator it uses, for a stream request.</summary>
	/// <remarks>The composite runs every validator registered for the request; validating a request without any throws
	/// <see cref="InvalidOperationException"/>.</remarks>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The stream item type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXStreamValidationBehavior<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IStreamRequest<TResponse>, IRequiresValidation
	{
		ArgumentNullException.ThrowIfNull(services);

		services.AddXCompositeValidator<TRequest>();
		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IStreamPipelineBehavior<TRequest, TResponse>, StreamValidationBehavior<TRequest, TResponse>>());
		return services;
	}

	/// <summary>Adds the validation behavior, and the composite validator it uses, for a paged stream request.</summary>
	/// <remarks>The composite runs every validator registered for the request; validating a request without any throws
	/// <see cref="InvalidOperationException"/>.</remarks>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The item type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXStreamPagedValidationBehavior<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IStreamPagedRequest<TResponse>, IRequiresValidation
	{
		ArgumentNullException.ThrowIfNull(services);

		services.AddXCompositeValidator<TRequest>();
		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IStreamPagedPipelineBehavior<TRequest, TResponse>, PagedValidationBehavior<TRequest, TResponse>>());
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

		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest, TResponse>, DataUnitOfWorkBehavior<TRequest, TResponse>>());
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

		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IPipelineBehavior<TRequest>, DataUnitOfWorkBehavior<TRequest>>());
		return services;
	}

	/// <summary>Adds the idempotency behavior for <typeparamref name="TRequest"/>.</summary>
	/// <remarks>The behavior needs an <see cref="IIdempotencyStore"/> (<c>AddXDataIdempotencyStore()</c>) and the
	/// response type in the HTTP JSON options. A non-positive <see cref="IdempotencyOptions.Retention"/> fails when the
	/// host starts, or when the options are first read.</remarks>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <typeparam name="TResponse">The response type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXIdempotencyBehavior<TRequest, TResponse>(this IServiceCollection services)
		where TRequest : class, IRequest<TResponse>, IIdempotentRequest, IRequiresDataUnitOfWork
	{
		ArgumentNullException.ThrowIfNull(services);

		AddIdempotencyOptions(services);
		services.XTryAddEnumerable(ServiceDescriptor.Scoped<
			IPipelineBehavior<TRequest, TResponse>,
			IdempotencyBehavior<TRequest, TResponse>>());
		return services;
	}

	/// <summary>Adds the idempotency behavior for a request without a response.</summary>
	/// <remarks>The behavior needs an <see cref="IIdempotencyStore"/> (<c>AddXDataIdempotencyStore()</c>). A
	/// non-positive <see cref="IdempotencyOptions.Retention"/> fails when the host starts, or when the options are
	/// first read.</remarks>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXIdempotencyBehavior<TRequest>(this IServiceCollection services)
		where TRequest : class, IRequest, IIdempotentRequest, IRequiresDataUnitOfWork
	{
		ArgumentNullException.ThrowIfNull(services);

		AddIdempotencyOptions(services);
		services.XTryAddEnumerable(
			ServiceDescriptor.Scoped<IPipelineBehavior<TRequest>, IdempotencyBehavior<TRequest>>());
		return services;
	}

	/// <summary>Adds the <see cref="IdempotencyOptions"/> the behavior reads, validated, once: the generated
	/// registration adds the behavior once per idempotent request.</summary>
	private static void AddIdempotencyOptions(IServiceCollection services)
	{
		// A keyed descriptor has no implementation for the unkeyed getters: it is skipped first.
		if (services.Any(static descriptor =>
			!descriptor.IsKeyedService && descriptor.ImplementationType == typeof(IdempotencyOptionsValidator)))
		{
			return;
		}

		services.AddSingleton<IValidateOptions<IdempotencyOptions>, IdempotencyOptionsValidator>();
		_ = services.AddOptions<IdempotencyOptions>().ValidateOnStart();
	}

	/// <summary>
	/// Registers how the <c>Idempotency-Key</c> header is set into <typeparamref name="TRequest"/>; the generated
	/// <c>AddX{Assembly}Handlers()</c> calls it for each request with a settable key. Registering a request type again
	/// does nothing.
	/// </summary>
	/// <typeparam name="TRequest">The request type.</typeparam>
	/// <param name="services">The service collection.</param>
	/// <param name="setKey">Returns the request with the key, such as
	/// <c>(request, key) =&gt; request with { IdempotencyKey = key }</c>.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXIdempotencyKey<TRequest>(
		this IServiceCollection services,
		Func<TRequest, string, TRequest> setKey)
		where TRequest : class, IIdempotentRequest
	{
		ArgumentNullException.ThrowIfNull(services);
		ArgumentNullException.ThrowIfNull(setKey);

		services.TryAddSingleton<IdempotencyKeySetters>();
		if (!services.Any(static descriptor =>
			!descriptor.IsKeyedService
			&& descriptor.ImplementationInstance is IdempotencyKeySetter setter
			&& setter.RequestType == typeof(TRequest)))
		{
			services.AddSingleton(new IdempotencyKeySetter(
				typeof(TRequest),
				(request, key) => setKey((TRequest)request, key)));
		}

		return services;
	}

	/// <summary>
	/// Registers <see cref="DataIdempotencyStore"/> (scoped, TryAdd) as the <see cref="IIdempotencyStore"/>, over the
	/// default <see cref="IDataUnitOfWork"/>, and the <see cref="IdempotencyOptions"/>.
	/// </summary>
	/// <remarks>Create the table with <see cref="IdempotencyTableScripts.GetCreateTableScript"/>. The idempotency
	/// behavior validates the options it reads. The events' retention purge (<c>AddXEventRetention()</c>) deletes the expired
	/// entries.</remarks>
	/// <param name="services">The service collection.</param>
	/// <param name="configure">Configures the options.</param>
	/// <returns>The service collection for chaining.</returns>
	public static IServiceCollection AddXDataIdempotencyStore(
		this IServiceCollection services,
		Action<IdempotencyOptions>? configure = null)
	{
		ArgumentNullException.ThrowIfNull(services);

		OptionsBuilder<IdempotencyOptions> options = services.AddOptions<IdempotencyOptions>();
		if (configure is not null)
		{
			_ = options.Configure(configure);
		}

		services.TryAddScoped<IIdempotencyStore, DataIdempotencyStore>();
		// The events' retention purge (AddXEventRetention) deletes the expired entries, through the registered store.
		services.XTryAddEnumerable(ServiceDescriptor.Scoped<IRetentionPurge, IdempotencyRetentionPurge>());
		return services;
	}
}
