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

public sealed partial class DataQueryArgsGenerator
{
	/// <summary>What the generator emits for one argument type.</summary>
	private sealed record ArgsTypeModel(
		string HintName,
		string? Namespace,
		EquatableArray<ContainerModel> Containers,
		string Keyword,
		string Name,
		string FullName,
		EquatableArray<SlotModel> Slots,
		EquatableArray<ParameterModel> Parameters,
		bool DeclaresReadSlots,
		bool ImplementsInterface,
		EquatableArray<DiagnosticInfo> Diagnostics,
		EquatableArray<string> OtherRequiredMembers = default);

	/// <summary>A containing type the partial declaration is nested in.</summary>
	private sealed record ContainerModel(string Keyword, string Name);

	/// <summary>
	/// One argument slot: a public readable property, in declaration order. <paramref name="IsNullable"/> says whether it can
	/// hold null: a Nullable&lt;T&gt; value, or a reference type not annotated non-null (oblivious counts as nullable).
	/// </summary>
	private sealed record SlotModel(string Name, bool IsInt, int ParameterIndex, bool Settable, bool IsNullable, bool IsRequired = false);

	/// <summary>A parameter of the constructor the placeholder calls.</summary>
	private sealed record ParameterModel(string Name, string Type);
}
