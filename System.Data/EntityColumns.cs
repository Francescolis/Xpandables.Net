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
using System.ComponentModel.DataAnnotations.Schema;
using System.Reflection;

namespace System.Data;

/// <summary>
/// The column a property maps to: its <see cref="ColumnAttribute"/> name, else its name; none when it is
/// <see cref="NotMappedAttribute"/>. The SQL builder and the mapper both resolve columns through it.
/// </summary>
internal static class EntityColumns
{
	/// <summary>Returns the column name of <paramref name="property"/>, or <see langword="null"/> when it is not mapped.</summary>
	internal static string? GetColumnName(PropertyInfo property) =>
		property.IsDefined(typeof(NotMappedAttribute), inherit: true)
			? null
			: property.GetCustomAttribute<ColumnAttribute>()?.Name ?? property.Name;
}
