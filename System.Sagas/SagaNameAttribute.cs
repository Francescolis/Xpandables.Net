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
namespace System.Sagas;

/// <summary>
/// Names a saga. The name and the version are persisted with every instance and its correlation keys: never derive them
/// from the class name, so that the class can be renamed or moved.
/// </summary>
/// <param name="name">The saga's name, unique in the database (at most 200 characters).</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SagaNameAttribute(string name) : Attribute
{
	/// <summary>Gets the saga's name.</summary>
	public string Name { get; } = name;

	/// <summary>Gets or sets the definition's version, 1 or more (1 by default). A breaking change of the definition is a new
	/// version on a new class; the running instances finish on the version they started on.</summary>
	public int Version { get; init; } = 1;
}

/// <summary>Excludes a type from the generated registrations of Xpandables.Generators (matched by name).</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
internal sealed class ExcludeFromRegistrationAttribute : Attribute;
