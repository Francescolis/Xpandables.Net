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
/// Provides access to the current correlation context for the executing operation.
/// </summary>
/// <remarks>Use this interface to retrieve contextual information about the operation being processed, such as
/// metadata or correlation identifiers. <see cref="Current"/> is the default <see cref="CorrelationContext"/> (both
/// identifiers <see langword="null"/>) when no context is available.</remarks>
public interface ICorrelationContextAccessor
{
	/// <summary>
	/// Gets the current correlation context associated with the executing operation.
	/// </summary>
	/// <remarks>Use this property to access contextual information about the ongoing operation, such as
	/// correlation identifiers or metadata relevant to event processing. The returned context may vary depending on the
	/// execution environment; it is the default <see cref="CorrelationContext"/> when no context is available.</remarks>
	CorrelationContext Current { get; }
}
