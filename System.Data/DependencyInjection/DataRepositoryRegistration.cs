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

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// A repository interface and its implementation, for
/// <see cref="IDataExtensions.AddXDataRepositories(IServiceCollection, ServiceLifetime, DataRepositoryRegistration[])"/>.
/// Built by <see cref="For{TRepository, TImplementation}"/>, which checks the pair at compile time and keeps the
/// implementation's constructors for the trimmer.
/// </summary>
public sealed class DataRepositoryRegistration
{
	private readonly Type _repository;

	[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
	private readonly Type _implementation;

	private DataRepositoryRegistration(Type repository, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type implementation)
	{
		_repository = repository;
		_implementation = implementation;
	}

	/// <summary>Registers <typeparamref name="TImplementation"/> as <typeparamref name="TRepository"/>.</summary>
	/// <typeparam name="TRepository">The repository interface.</typeparam>
	/// <typeparam name="TImplementation">The implementation.</typeparam>
	/// <returns>The registration.</returns>
	public static DataRepositoryRegistration For<TRepository, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>()
		where TRepository : class, System.Data.IDataRepository
		where TImplementation : class, TRepository =>
		new(typeof(TRepository), typeof(TImplementation));

	internal ServiceDescriptor Describe(ServiceLifetime lifetime) => new(_repository, _implementation, lifetime);
}
