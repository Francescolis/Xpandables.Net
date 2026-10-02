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

namespace System.Optionals;

public sealed partial class OptionalJsonConverterGenerator
{
	/// <summary>One closed <c>Optional&lt;T&gt;</c> reference: the value type to register, or the diagnostic that stops it.</summary>
	/// <param name="TypeName">The value type, fully qualified; empty when there is a diagnostic.</param>
	/// <param name="Diagnostics">The diagnostics; any of them stops the registration.</param>
	/// <param name="SuppressedIds">The ids a reference to the value type raises (see <c>Usage.SuppressedIds</c>).</param>
	private sealed record OptionalTypeModel(string TypeName, EquatableArray<DiagnosticInfo> Diagnostics, EquatableArray<string> SuppressedIds = default);
}
