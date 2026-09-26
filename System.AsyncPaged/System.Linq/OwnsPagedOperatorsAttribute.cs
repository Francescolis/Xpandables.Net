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
using System.Diagnostics;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Linq;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Names the <see cref="AsyncEnumerable"/> operators whose paged overloads the marked class declares. The
/// paged-operator generator (System.Generators, run by the drift test) writes the generated overloads of those
/// names into <c>System.Linq/Generated/{Class}.PagedOperators.g.cs</c>, as a part of the marked class.
/// </summary>
/// <remarks>
/// The declaring type is part of a method's binary identity, so this routing freezes where each operator lives.
/// The attribute is source-only (<see cref="ConditionalAttribute"/> on a symbol nobody defines): it never reaches
/// the compiled assembly.
/// </remarks>
/// <param name="names">The operator names the marked class owns.</param>
[Conditional("XPANDABLES_PAGED_OPERATORS")]
[AttributeUsage(AttributeTargets.Class)]
internal sealed class OwnsPagedOperatorsAttribute(params string[] names) : Attribute
{
	/// <summary>Gets the operator names the marked class owns.</summary>
	public IReadOnlyList<string> Names { get; } = names;
}
