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
using System.Generators;

namespace System.Data;

public sealed partial class DataValueGenerator
{
	/// <summary>One data value: what its registration needs, and the diagnostics that stop it.</summary>
	/// <param name="FullyQualifiedName">The value object type, fully qualified.</param>
	/// <param name="PrimitiveTypeName">The wrapped scalar type, fully qualified.</param>
	/// <param name="WrapExpression">The expression creating a value from <c>primitive</c>.</param>
	/// <param name="ValueProperty">The property holding the primitive.</param>
	/// <param name="Diagnostics">The diagnostics; any of them stops the registration.</param>
	/// <param name="SuppressedIds">The ids a reference to the value or its primitive raises (see <c>Usage.SuppressedIds</c>).</param>
	private sealed record ValueModel(
		string FullyQualifiedName,
		string PrimitiveTypeName,
		string WrapExpression,
		string ValueProperty,
		EquatableArray<DiagnosticInfo> Diagnostics,
		EquatableArray<string> SuppressedIds = default);
}
