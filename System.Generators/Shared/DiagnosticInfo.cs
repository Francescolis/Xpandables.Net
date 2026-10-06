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

/// <summary>A diagnostic that compares by value, so that it can live in an incremental model.</summary>
internal sealed record DiagnosticInfo(DiagnosticDescriptor Descriptor, LocationInfo? Location, EquatableArray<string> Arguments)
{
	public static DiagnosticInfo Create(DiagnosticDescriptor descriptor, Location? location, params string[] arguments) =>
		new(descriptor, LocationInfo.From(location), arguments.ToEquatableArray());

	public Diagnostic ToDiagnostic() =>
		Diagnostic.Create(Descriptor, Location?.ToLocation() ?? Microsoft.CodeAnalysis.Location.None, [.. Arguments.Items]);

	/// <summary>Reports each of <paramref name="diagnostics"/> once: a type declared twice yields its diagnostics twice.</summary>
	public static void ReportDistinct(SourceProductionContext context, IEnumerable<DiagnosticInfo> diagnostics)
	{
		foreach (DiagnosticInfo diagnostic in diagnostics.Distinct())
		{
			context.ReportDiagnostic(diagnostic.ToDiagnostic());
		}
	}
}
