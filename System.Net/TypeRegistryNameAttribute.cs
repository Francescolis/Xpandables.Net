/*******************************************************************************
 * Copyright (C) 2024 Kamersoft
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
/// The base of the attributes that declare the stable name under which a type is registered with
/// <see cref="CacheTypeResolver"/> and written wherever a type name is persisted.
/// </summary>
/// <remarks>
/// <para>Without it a type is registered under its simple CLR name, which couples stored data to the class
/// name: renaming the class orphans every value written under the old name, and two types with the same
/// simple name in different namespaces collide.</para>
/// <para>Every registration path reads this attribute — including the assembly scans of
/// <see cref="CacheTypeResolver"/> — so a type is always resolved under the name it is written with.
/// Apply <see cref="RegisteredTypeNameAttribute"/>, or a specialised attribute such as
/// <c>EventNameAttribute</c> for events.</para>
/// </remarks>
/// <param name="name">The stable name. Must not be null or whitespace.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = false)]
public abstract class TypeRegistryNameAttribute(string name) : Attribute
{
	/// <summary>
	/// Gets the stable name of the decorated type.
	/// </summary>
	public string Name { get; } = string.IsNullOrWhiteSpace(name)
		? throw new ArgumentException("A registered type name must not be null or whitespace.", nameof(name))
		: name;
}

/// <summary>
/// Declares the stable name under which a type is registered with <see cref="CacheTypeResolver"/>.
/// </summary>
/// <example>
/// <code>
/// [RegisteredTypeName("Billing.Invoice.v1")]
/// public sealed record Invoice(Guid Id);
/// </code>
/// </example>
/// <param name="name">The stable name. Must not be null or whitespace.</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = false)]
public sealed class RegisteredTypeNameAttribute(string name) : TypeRegistryNameAttribute(name);
