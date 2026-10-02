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

using Microsoft.Extensions.DependencyInjection;

namespace System;

/// <summary>
/// Provides a <see cref="Lazy{T}"/> over a service resolved from the <see cref="IServiceProvider"/>, for registering
/// <see cref="Lazy{T}"/> as an open generic service.
/// </summary>
/// <remarks>The service is resolved with <c>GetRequiredService&lt;T&gt;()</c> on the first access to
/// <see cref="Lazy{T}.Value"/>, once, thread-safely: a missing registration throws
/// <see cref="InvalidOperationException"/> from that access (and from every later one). Read the value while the
/// provider is alive: after its scope is disposed, the read throws <see cref="ObjectDisposedException"/>.</remarks>
/// <typeparam name="T">The type of the service to be resolved.</typeparam>
/// <param name="provider">The service provider that resolves <typeparamref name="T"/>.</param>
/// <exception cref="ArgumentNullException"><paramref name="provider"/> is <see langword="null"/>.</exception>
// Lazy<T> carries the annotation; the service itself is built by the container, never through that constructor.
public sealed class LazyResolved<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] T>(IServiceProvider provider) :
	Lazy<T>((provider ?? throw new ArgumentNullException(nameof(provider))).GetRequiredService<T>)
	where T : notnull
{
}
