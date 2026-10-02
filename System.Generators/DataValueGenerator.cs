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
using System.Generators;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Data;

/// <summary>
/// Generates, for each type declared with <c>[System.Data.DataValue]</c> (on the type, or on the assembly with the type as
/// argument), its registration in <c>DataValues</c>: how the value object unwraps to the scalar stored in its column and
/// wraps it back. One module initializer per assembly registers them, so Xpandables.Data converts value objects without
/// reflection.
/// </summary>
[Generator]
public sealed partial class DataValueGenerator : IIncrementalGenerator
{
	/// <summary>The tracking name of the step that turns one declaration into its value models.</summary>
	internal const string ValuesStep = "DataValueTypes";

	private const string AttributeMetadataName = "System.Data.DataValueAttribute";

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<ValueModel> values = context.SyntaxProvider
			.ForAttributeWithMetadataName(
				AttributeMetadataName,
				static (node, _) => node is TypeDeclarationSyntax or CompilationUnitSyntax,
				static (syntaxContext, cancellationToken) => Parser.Parse(syntaxContext, cancellationToken))
			.SelectMany(static (models, _) => models.Items)
			.WithTrackingName(ValuesStep);

		IncrementalValueProvider<string> assemblyName = context.CompilationProvider
			.Select(static (compilation, _) => compilation.AssemblyName ?? "Assembly");

		context.RegisterSourceOutput(
			values.Collect().Combine(assemblyName),
			static (sourceContext, input) => Emit(sourceContext, input.Left, input.Right));
	}

	private static void Emit(SourceProductionContext context, ImmutableArray<ValueModel> values, string assemblyName)
	{
		var emitted = new List<ValueModel>();
		var seen = new HashSet<string>(StringComparer.Ordinal);
		var reported = new HashSet<DiagnosticInfo>();

		foreach (ValueModel value in values)
		{
			foreach (DiagnosticInfo diagnostic in value.Diagnostics)
			{
				if (reported.Add(diagnostic))
				{
					context.ReportDiagnostic(diagnostic.ToDiagnostic());
				}
			}

			// A type declared twice (on itself and on the assembly) is registered once.
			if (value.Diagnostics.Items.Length == 0 && seen.Add(value.FullyQualifiedName))
			{
				emitted.Add(value);
			}
		}

		if (emitted.Count > 0)
		{
			context.AddSource("DataValues.Registrations.g.cs", GeneratedText.Crlf(Emitter.EmitRegistrations(emitted, assemblyName)));
		}
	}
}
