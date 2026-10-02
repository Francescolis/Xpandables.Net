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
namespace System.Events.Data;

/// <summary>
/// Defines a marker interface to indicate that the request requires 
/// its aggregate dependency to be stored after successful processing.
/// </summary>
/// <remarks>Implementing this interface indicates that a type depends on aggregate storage for its operations or
/// state management. This interface is typically used in scenarios where dependency injection or service location is
/// employed to provide storage capabilities. Xpandables.Events only declares the marker: no component of the library
/// reads it, so a pipeline behavior of your own acts on it.</remarks>
#pragma warning disable CA1040 // Avoid empty interfaces
public interface IRequiresEventStorage;
#pragma warning restore CA1040 // Avoid empty interfaces
