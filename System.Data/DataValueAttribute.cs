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
namespace System.Data;

/// <summary>
/// Declares a data value: a value object (<c>OrderId</c>, <c>Email</c>) stored in one column as the single scalar it
/// wraps. The Xpandables source generator registers its conversions with <see cref="DataValues"/> at compile time, so a
/// data value is read, written, compared and bound as its primitive without reflection.
/// </summary>
/// <remarks>
/// <para>The type needs a public constructor with one parameter (or a public static <c>From</c>/<c>Create</c> method
/// taking one) and a public property of that parameter's type, which holds the primitive: typically
/// <c>public readonly record struct OrderId(Guid Value);</c>.</para>
/// <para>Put the attribute on the type, or on the assembly with the type as argument for a type you do not own
/// (<c>[assembly: DataValue(typeof(ThirdParty.Email))]</c>).</para>
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
public sealed class DataValueAttribute : Attribute
{
	/// <summary>Declares the type the attribute is applied to.</summary>
	public DataValueAttribute()
	{
	}

	/// <summary>Declares <paramref name="valueType"/>; used on the assembly.</summary>
	/// <param name="valueType">The type to declare.</param>
	public DataValueAttribute(Type valueType) => ValueType = valueType;

	/// <summary>The type declared on the assembly, or <see langword="null"/> when the attribute is on the type itself.</summary>
	public Type? ValueType { get; }
}
