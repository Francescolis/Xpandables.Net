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
/// Generates <c>AddXDataRepositoriesGenerated(IServiceCollection, ServiceLifetime)</c> for an assembly that declares
/// data repositories: each sealed, non-generic class implementing <c>System.Data.IDataRepository</c> is registered under
/// each of its repository interfaces — without reflection or assembly scanning.
/// </summary>
[Generator]
public sealed partial class DataRepositoryRegistrationGenerator : IIncrementalGenerator
{
	/// <summary>The tracking name of the step that turns one class declaration into its model.</summary>
	internal const string TypesStep = "DataRepositoryTypes";

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<RepositoryModel> repositories = context.SyntaxProvider
			.CreateSyntaxProvider(
				static (node, _) => node is ClassDeclarationSyntax { BaseList: not null },
				static (syntaxContext, cancellationToken) => Parser.Parse(syntaxContext, cancellationToken))
			.Where(static model => model is not null)
			.Select(static (model, _) => model!)
			.WithTrackingName(TypesStep);

		context.RegisterSourceOutput(repositories.Collect(), static (sourceContext, models) =>
		{
			if (models.IsEmpty)
			{
				return;
			}

			RepositoryModel[] distinct = [.. models.Distinct().OrderBy(static model => model.Implementation, StringComparer.Ordinal)];
			sourceContext.AddSource("Services.DataRepositories.g.cs", GeneratedText.Crlf(Emitter.Emit(distinct)));
		});
	}

	/// <summary>A repository class and the repository interfaces it is registered under.</summary>
	private sealed record RepositoryModel(string Implementation, EquatableArray<string> Interfaces, EquatableArray<string> SuppressedIds);
}
