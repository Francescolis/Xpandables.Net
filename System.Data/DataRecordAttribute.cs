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
/// Declares a data record: a type the library reads from and writes to the database. The Xpandables source generator
/// emits its metadata and row reader at compile time, so the library reflects over nothing at run time.
/// </summary>
/// <remarks>
/// <para>Put the attribute on the type (<c>[DataRecord] public sealed class Order { … }</c>), or on the assembly with the
/// type as argument for a type you do not own (<c>[assembly: DataRecord(typeof(ThirdParty.Customer))]</c>).</para>
/// <para>The generator reads <c>[Table]</c>, <c>[Column]</c>, <c>[NotMapped]</c>, <c>[Key]</c> (else a property named
/// <c>Id</c>), <c>[DatabaseGenerated]</c>, <c>[Timestamp]</c>, <c>[ConcurrencyCheck]</c>, <c>[Required]</c> and the
/// nullable annotations.</para>
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
public sealed class DataRecordAttribute : Attribute
{
	/// <summary>Declares the type the attribute is applied to.</summary>
	public DataRecordAttribute()
	{
	}

	/// <summary>Declares <paramref name="recordType"/>; used on the assembly.</summary>
	/// <param name="recordType">The type to declare.</param>
	public DataRecordAttribute(Type recordType) => RecordType = recordType;

	/// <summary>The type declared on the assembly, or <see langword="null"/> when the attribute is on the type itself.</summary>
	public Type? RecordType { get; }
}
