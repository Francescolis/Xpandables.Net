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
using System.Collections.Immutable;

using Microsoft.CodeAnalysis;

namespace System.Generators;

/// <summary>
/// The public registration types named after the assembly (<see cref="Identifiers.Assembly"/>), which two assemblies
/// whose names map to one identifier (<c>My.App</c>, <c>MyApp</c>) both generate.
/// </summary>
internal static class GeneratedNames
{
	public static readonly DiagnosticDescriptor Collision = new(
		"XGN001",
		"Generated type collides with a referenced assembly's",
		"'{0}' is generated here and by the referenced assembly '{1}', whose name maps to the same identifier: calls to its extension methods are ambiguous (CS0121) where both are visible; rename one of the assemblies",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	/// <summary>
	/// The names of the referenced assemblies declaring <paramref name="metadataName"/> as a type this compilation can
	/// see, sorted. A reference bound only through an extern alias is skipped: its types are not in the global
	/// namespace, so nothing is ambiguous. Not detected: a project that references two such assemblies but generates
	/// nothing itself (it gets CS0121 at the call).
	/// </summary>
	public static EquatableArray<string> Colliding(Compilation compilation, string metadataName, CancellationToken cancellationToken)
	{
		var names = new List<string>();

		foreach (IAssemblySymbol assembly in compilation.SourceModule.ReferencedAssemblySymbols)
		{
			cancellationToken.ThrowIfCancellationRequested();

			ImmutableArray<string> aliases = compilation.GetMetadataReference(assembly)?.Properties.Aliases ?? [];
			if (!aliases.IsEmpty && !aliases.Contains("global"))
			{
				continue;
			}

			if (assembly.GetTypeByMetadataName(metadataName) is { } type && compilation.IsSymbolAccessibleWithin(type, compilation.Assembly))
			{
				names.Add(assembly.Name);
			}
		}

		return names.OrderBy(static name => name, StringComparer.Ordinal).ToEquatableArray();
	}

	/// <summary>Reports <see cref="Collision"/> once per colliding assembly.</summary>
	public static void Report(SourceProductionContext context, string metadataName, EquatableArray<string> colliding)
	{
		foreach (string assembly in colliding.Items)
		{
			context.ReportDiagnostic(Diagnostic.Create(Collision, Location.None, metadataName, assembly));
		}
	}
}
