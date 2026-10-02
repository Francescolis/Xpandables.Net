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
/// Generates, for each type declared with <c>[System.Data.DataRecord]</c> (on the type, or on the assembly with the type
/// as argument), a <c>DataRecordMetadata&lt;T&gt;</c> — table, columns, constructors, a row reader and a value reader —
/// and one module initializer per assembly registering them in <c>DataRecords</c>. Xpandables.Data then reads and writes
/// the type without reflection.
/// </summary>
[Generator]
public sealed partial class DataRecordGenerator : IIncrementalGenerator
{
	/// <summary>The tracking name of the step that turns one declaration into its record models.</summary>
	internal const string RecordsStep = "DataRecordTypes";

	private const string AttributeMetadataName = "System.Data.DataRecordAttribute";

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<RecordModel> records = context.SyntaxProvider
			.ForAttributeWithMetadataName(
				AttributeMetadataName,
				static (node, _) => node is TypeDeclarationSyntax or CompilationUnitSyntax,
				static (syntaxContext, cancellationToken) => Parser.Parse(syntaxContext, cancellationToken))
			.SelectMany(static (models, _) => models.Items)
			.WithTrackingName(RecordsStep);

		IncrementalValueProvider<string> assemblyName = context.CompilationProvider
			.Select(static (compilation, _) => compilation.AssemblyName ?? "Assembly");

		context.RegisterSourceOutput(
			records.Collect().Combine(assemblyName),
			static (sourceContext, input) => Emit(sourceContext, input.Left, input.Right));
	}

	private static void Emit(SourceProductionContext context, ImmutableArray<RecordModel> records, string assemblyName)
	{
		var emitted = new List<RecordModel>();
		var seen = new HashSet<string>(StringComparer.Ordinal);
		var reported = new HashSet<DiagnosticInfo>();

		foreach (RecordModel record in records)
		{
			foreach (DiagnosticInfo diagnostic in record.Diagnostics)
			{
				if (reported.Add(diagnostic))
				{
					context.ReportDiagnostic(diagnostic.ToDiagnostic());
				}
			}

			// A type declared twice (on itself and on the assembly, or by two partial declarations) is emitted once.
			if (record.HasErrors || !seen.Add(record.FullyQualifiedName))
			{
				continue;
			}

			context.AddSource(record.HintName, GeneratedText.Crlf(Emitter.EmitRecord(record)));
			emitted.Add(record);
		}

		if (emitted.Count > 0)
		{
			context.AddSource("DataRecords.Registrations.g.cs", GeneratedText.Crlf(Emitter.EmitRegistrations(emitted, assemblyName)));
		}
	}
}
