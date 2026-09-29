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
using Microsoft.CodeAnalysis;

namespace System.Generators;

/// <summary>The CLR types a column holds, shared by the data record and data value generators.</summary>
internal static class ColumnTypes
{
	/// <summary>Determines whether <paramref name="type"/> (or the type a <c>Nullable&lt;T&gt;</c> wraps) is a column type.</summary>
	public static bool IsScalar(ITypeSymbol type)
	{
		if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
		{
			type = nullable.TypeArguments[0];
		}

		if (type.TypeKind == TypeKind.Enum || type is IArrayTypeSymbol { Rank: 1, ElementType.SpecialType: SpecialType.System_Byte })
		{
			return true;
		}

		switch (type.SpecialType)
		{
			case SpecialType.System_Boolean:
			case SpecialType.System_Char:
			case SpecialType.System_SByte:
			case SpecialType.System_Byte:
			case SpecialType.System_Int16:
			case SpecialType.System_UInt16:
			case SpecialType.System_Int32:
			case SpecialType.System_UInt32:
			case SpecialType.System_Int64:
			case SpecialType.System_UInt64:
			case SpecialType.System_Single:
			case SpecialType.System_Double:
			case SpecialType.System_Decimal:
			case SpecialType.System_String:
			case SpecialType.System_DateTime:
			case SpecialType.System_IntPtr:
			case SpecialType.System_UIntPtr:
			case SpecialType.System_Object:
				return true;
			default:
				break;
		}

		return type.ToDisplayString() is "System.Guid" or "System.DateTimeOffset" or "System.DateOnly" or "System.TimeOnly"
			or "System.TimeSpan" or "System.Int128" or "System.UInt128" or "System.Half";
	}

	/// <summary>
	/// Determines whether <paramref name="type"/> can be the primitive of a data value: a column type with one meaning in
	/// every database (not <see cref="object"/> nor a native-sized integer).
	/// </summary>
	public static bool IsValuePrimitive(ITypeSymbol type) =>
		IsScalar(type) && type.SpecialType is not (SpecialType.System_Object or SpecialType.System_IntPtr or SpecialType.System_UIntPtr);
}
