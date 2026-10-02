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

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Data;

/// <summary>
/// Incremental source generator for types marked <c>[System.Data.DataQueryArgs]</c>: emits the
/// <c>IDataQueryArgs</c> implementation — a <c>ReadSlots()</c> listing the public properties in
/// declaration order — and a module initializer registering the slot names and a placeholder
/// factory that calls the real constructor with the paging markers in place. The compiled-query
/// machinery discovers nothing about the type at run time.
/// </summary>
[Generator]
public sealed partial class DataQueryArgsGenerator : IIncrementalGenerator
{
	/// <summary>The tracking name of the step that turns one marked type into its model.</summary>
	internal const string TypesStep = "DataQueryArgsTypes";

	private const string AttributeMetadataName = "System.Data.DataQueryArgsAttribute";

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<ArgsTypeModel> types = context.SyntaxProvider
			.ForAttributeWithMetadataName(
				AttributeMetadataName,
				static (node, _) => node is TypeDeclarationSyntax,
				static (syntaxContext, cancellationToken) => Parser.Parse(syntaxContext, cancellationToken))
			.Where(static model => model is not null)
			.Select(static (model, _) => model!)
			.WithTrackingName(TypesStep);

		context.RegisterSourceOutput(types, static (sourceContext, model) =>
		{
			foreach (DiagnosticInfo diagnostic in model.Diagnostics)
			{
				sourceContext.ReportDiagnostic(diagnostic.ToDiagnostic());
			}

			if (model.Diagnostics.Items.Any(static d => d.Descriptor.DefaultSeverity == DiagnosticSeverity.Error))
			{
				return;
			}

			sourceContext.AddSource($"{model.HintName}.DataQueryArgs.g.cs", GeneratedText.Crlf(Emitter.Emit(model)));
		});
	}
}
