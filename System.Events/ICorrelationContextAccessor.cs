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
using System.Runtime.InteropServices;

namespace System.Events;

/// <summary>
/// Provides access to the current correlation context for the executing operation.
/// </summary>
/// <remarks>Use this interface to retrieve contextual information about the operation being processed, such as
/// metadata or correlation identifiers. The value of <see cref="Current"/> may be <c>null</c> if no event context is
/// available.</remarks>
public interface ICorrelationContextAccessor
{
	/// <summary>
	/// Gets the current correlation context associated with the executing operation.
	/// </summary>
	/// <remarks>Use this property to access contextual information about the ongoing operation, such as
	/// correlation identifiers or metadata relevant to event processing. The returned context may vary depending on the
	/// execution environment and may be null if no event context is available.</remarks>
	CorrelationContext Current { get; }
}

/// <summary>
/// Provides contextual information for an operation or event, including correlation and causation identifiers used for
/// tracing and diagnostics.
/// </summary>
/// <remarks>Use this type to propagate correlation and causation identifiers across service or process
/// boundaries. This enables consistent tracking of operations for logging, diagnostics, and distributed tracing
/// scenarios. The identifiers are typically used to relate events and requests in complex, distributed
/// systems.</remarks>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct CorrelationContext
{
	/// <summary>
	/// Gets the correlation identifier associated with the current operation or request.
	/// </summary>
	/// <remarks>Use this property to track or relate operations across system boundaries for diagnostics or
	/// logging purposes. The value is typically propagated between services to enable end-to-end tracing.</remarks>
	public string? CorrelationId { get; init; }

	/// <summary>
	/// Gets the identifier that represents the cause of the current operation or event, if available.
	/// </summary>
	/// <remarks>Use this property to track the origin or triggering action of an operation, such as for
	/// distributed tracing or correlation in event-driven systems. The value is typically propagated across service
	/// boundaries to maintain context.</remarks>
	public string? CausationId { get; init; }
}
