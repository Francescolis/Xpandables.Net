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
using System.Data;
using System.Diagnostics.CodeAnalysis;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

public static partial class IDataExtensions
{
	// An explicit registration: it replaces the registrations of the service under the same key, whatever the order.
	internal static IServiceCollection ReplaceService(this IServiceCollection services, ServiceDescriptor descriptor)
	{
		for (int index = services.Count - 1; index >= 0; index--)
		{
			if (services[index].ServiceType == descriptor.ServiceType && Equals(services[index].ServiceKey, descriptor.ServiceKey))
			{
				services.RemoveAt(index);
			}
		}

		services.Add(descriptor);
		return services;
	}

	// A repository works on a connection scope, which is scoped: a singleton would keep the first scope's connection.
	private static ServiceLifetime RepositoryLifetime(ServiceLifetime lifetime) =>
		lifetime is ServiceLifetime.Singleton
			? throw new ArgumentOutOfRangeException(nameof(lifetime), lifetime,
				"A repository works on a connection scope, which is scoped: it cannot be a singleton.")
			: lifetime;

	// Builds TImplementation on a database: the database services its constructors ask for (connection scope, SQL services,
	// interceptor chain) are those of the database, passed by an ObjectFactory made once; anything else comes from the
	// container.
	internal static Func<IServiceProvider, object?, TImplementation> DatabaseActivator<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>()
		where TImplementation : class
	{
		Type[] parameterTypes = [.. typeof(TImplementation).GetConstructors().SelectMany(constructor => constructor.GetParameters()).Select(parameter => parameter.ParameterType)];
		bool Takes(Type type) => parameterTypes.Any(parameterType => parameterType.IsAssignableFrom(type) && parameterType != typeof(object));
		bool takesScope = Takes(typeof(IDataConnectionScope));
		bool takesAccessor = Takes(typeof(IDataSqlServiceAccessor));
		bool takesInterceptor = Takes(typeof(IDataCommandInterceptor));

		Type[] argumentTypes =
		[
			.. takesScope ? [typeof(IDataConnectionScope)] : Array.Empty<Type>(),
			.. takesAccessor ? [typeof(IDataSqlServiceAccessor)] : Array.Empty<Type>(),
			.. takesInterceptor ? [typeof(IDataCommandInterceptor)] : Array.Empty<Type>(),
		];
		ObjectFactory<TImplementation> factory = ActivatorUtilities.CreateFactory<TImplementation>(argumentTypes);

		return (provider, databaseKey) =>
		{
			object?[] arguments = new object?[argumentTypes.Length];
			int index = 0;
			if (takesScope)
			{
				arguments[index++] = DatabaseService<IDataConnectionScope>(provider, databaseKey);
			}

			if (takesAccessor)
			{
				arguments[index++] = DatabaseService<IDataSqlServiceAccessor>(provider, databaseKey);
			}

			if (takesInterceptor)
			{
				arguments[index] = OptionalDatabaseService<IDataCommandInterceptor>(provider, databaseKey);
			}

			return factory(provider, arguments);
		};
	}
}
