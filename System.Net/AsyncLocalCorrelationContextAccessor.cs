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
namespace System;

/// <summary>
/// Provides access to the current correlation context for the logical execution flow using asynchronous local storage.
/// </summary>
/// <remarks>
/// <para>This accessor ensures that the correlation context is preserved across asynchronous calls within the same
/// logical operation. It is suitable for scenarios where correlation context must flow with async operations, such as in web
/// request handling or background tasks.</para>
/// <para><strong>Lifecycle:</strong> The <see cref="AsyncLocal{T}"/> value automatically flows into child async
/// contexts but is isolated — changes in a child do not propagate back to the parent. The storage is static: every
/// instance of this accessor reads and writes the same ambient context. In long-running or
/// high-throughput scenarios (e.g., background services or fire-and-forget tasks), always use
/// <see cref="CorrelationContextScopeExtensions.BeginScope"/> to ensure the context is restored (or cleared)
/// when the operation completes:</para>
/// <code>
/// using var scope = accessor.BeginScope(eventContext);
/// // ... operations that need the context
/// // context is automatically restored on dispose
/// </code>
/// </remarks>
public sealed class AsyncLocalCorrelationContextAccessor : ICorrelationContextAccessor
{
	private static readonly AsyncLocal<CorrelationContext?> s_current = new();

	/// <inheritdoc/>
	/// <remarks>Returns the default <see cref="CorrelationContext"/> when no scope is active.</remarks>
	public CorrelationContext Current => s_current.Value ?? default;

	/// <summary>
	/// Sets the current correlation context for the logical execution flow and returns a scope that restores the
	/// previous one (or no context at all) when disposed.
	/// </summary>
	/// <param name="context">The correlation context to associate with the current flow.</param>
	/// <returns>The scope to dispose when the context no longer applies.</returns>
	internal static IDisposable EnterScope(CorrelationContext context) =>
		AsyncLocalScope<CorrelationContext?>.Begin(s_current, context);
}
