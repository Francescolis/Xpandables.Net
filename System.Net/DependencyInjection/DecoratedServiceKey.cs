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
#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// The key under which a decorator (<see cref="IServiceDecoratorExtensions"/>) keeps the registration it wraps: the
/// decoration resolves it. <see cref="IServiceDecoratorExtensions.XTryAddEnumerable(IServiceCollection, ServiceDescriptor)"/>
/// reads it to recognise an implementation that is registered and decorated.
/// </summary>
public sealed class DecoratedServiceKey
{
	internal DecoratedServiceKey(Type? implementationType, object? serviceKey)
	{
		ImplementationType = implementationType;
		ServiceKey = serviceKey;
	}

	/// <summary>Gets the implementation of the decorated registration: its type, its instance's type or its factory's
	/// result type; <see langword="null"/> when unknown.</summary>
	public Type? ImplementationType { get; }

	/// <summary>Gets the key of the decorated registration; <see langword="null"/> for a non-keyed one.</summary>
	public object? ServiceKey { get; }
}
