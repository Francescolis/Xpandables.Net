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

namespace System.Optionals;

/// <summary>
/// Generates, for every closed <c>System.Optionals.Optional&lt;T&gt;</c> the compilation's source names (outside the
/// built-in value types the converter factory already handles), a module-initializer registration of its JSON converter
/// with <c>OptionalJsonConverters</c>. Xpandables.Net then serializes those types without reflection.
/// </summary>
[Generator]
public sealed partial class OptionalJsonConverterGenerator : IIncrementalGenerator
{
	/// <summary>The tracking name of the step that turns one <c>Optional&lt;T&gt;</c> reference into its model.</summary>
	internal const string TypesStep = "OptionalTypes";

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<OptionalTypeModel> types = context.SyntaxProvider
			.CreateSyntaxProvider(
				static (node, _) => node is GenericNameSyntax { Identifier.ValueText: "Optional", TypeArgumentList.Arguments.Count: 1 },
				static (syntaxContext, cancellationToken) => Parser.Parse(syntaxContext, cancellationToken))
			.Where(static model => model is not null)
			.Select(static (model, _) => model!)
			.WithTrackingName(TypesStep);

		IncrementalValueProvider<string> assemblyName = context.CompilationProvider
			.Select(static (compilation, _) => compilation.AssemblyName ?? "Assembly");

		IncrementalValueProvider<ImmutableArray<OptionalTypeModel>> all = types.Collect();

		// The diagnostics show in the IDE; the registration file, which no code references, is built at compile time only.
		context.RegisterSourceOutput(all, static (sourceContext, models) => Report(sourceContext, models));
		context.RegisterImplementationSourceOutput(
			all.Combine(assemblyName),
			static (sourceContext, input) => Emit(sourceContext, input.Left, input.Right));
	}

	private static void Report(SourceProductionContext context, ImmutableArray<OptionalTypeModel> types)
	{
		var reported = new HashSet<DiagnosticInfo>();

		foreach (OptionalTypeModel type in types)
		{
			foreach (DiagnosticInfo diagnostic in type.Diagnostics)
			{
				if (reported.Add(diagnostic))
				{
					context.ReportDiagnostic(diagnostic.ToDiagnostic());
				}
			}
		}
	}

	private static void Emit(SourceProductionContext context, ImmutableArray<OptionalTypeModel> types, string assemblyName)
	{
		var registered = new SortedSet<string>(StringComparer.Ordinal);
		var suppressed = new SortedSet<string>(StringComparer.Ordinal);

		foreach (OptionalTypeModel type in types.Where(static type => type.Diagnostics.Length == 0))
		{
			_ = registered.Add(type.TypeName);
			suppressed.UnionWith(type.SuppressedIds.Items);
		}

		if (registered.Count > 0)
		{
			context.AddSource("OptionalJsonConverters.Registrations.g.cs", GeneratedText.Crlf(Emitter.EmitRegistrations(registered, suppressed, assemblyName)));
		}
	}
}
