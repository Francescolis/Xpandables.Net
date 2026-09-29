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

/// <summary>The types read from a single column: one rule for the mapper and for the classification of selectors.</summary>
internal static class ScalarTypes
{
	/// <summary>Returns whether <paramref name="type"/>, or its underlying type when nullable, is read from one column (a data value too).</summary>
	internal static bool IsScalar(Type type)
	{
		Type underlying = Nullable.GetUnderlyingType(type) ?? type;

		return underlying.IsPrimitive
			|| underlying.IsEnum
			|| underlying == typeof(string)
			|| underlying == typeof(decimal)
			|| underlying == typeof(Guid)
			|| underlying == typeof(DateTime)
			|| underlying == typeof(DateTimeOffset)
			|| underlying == typeof(DateOnly)
			|| underlying == typeof(TimeOnly)
			|| underlying == typeof(TimeSpan)
			|| underlying == typeof(byte[])
			|| underlying == typeof(Int128)
			|| underlying == typeof(UInt128)
			|| underlying == typeof(Half)
			|| DataValues.IsRegistered(underlying);
	}
}
