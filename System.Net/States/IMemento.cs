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
namespace System.States;

/// <summary>
/// Represents a memento interface for capturing and restoring the state of 
/// an object.
/// </summary>
[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1040:Avoid empty interfaces", Justification = "A marker interface: it constrains the memento type parameter of originators and snapshots, which an attribute cannot do.")]
public interface IMemento;

/// <summary>
/// Declares the stable name under which a memento type is persisted in a snapshot.
/// </summary>
/// <remarks>Without it a memento is stored under its simple type name, and renaming the type makes the
/// snapshots written under the old name unreadable (they are then ignored, and the aggregate rebuilt from its
/// events). The name is a <see cref="TypeRegistryNameAttribute"/>, resolved like an event name.</remarks>
/// <param name="name">The stable name. Must not be null or whitespace.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = false)]
public sealed class MementoNameAttribute(string name) : TypeRegistryNameAttribute(name);

