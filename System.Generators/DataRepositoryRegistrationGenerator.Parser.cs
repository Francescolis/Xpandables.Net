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
using System.Threading;

using Microsoft.CodeAnalysis;

namespace System.Data;

public sealed partial class DataRepositoryRegistrationGenerator
{
	/// <summary>Turns a class declaration into a repository model, or nothing.</summary>
	private static class Parser
	{
		private const string RepositoryMetadataName = "System.Data.IDataRepository";
		private const string ServiceDescriptorMetadataName = "Microsoft.Extensions.DependencyInjection.ServiceDescriptor";

		public static RepositoryModel? Parse(GeneratorSyntaxContext context, CancellationToken cancellationToken)
		{
			Compilation compilation = context.SemanticModel.Compilation;
			if (context.SemanticModel.GetDeclaredSymbol(context.Node, cancellationToken) is not INamedTypeSymbol type
				|| compilation.GetTypeByMetadataName(RepositoryMetadataName) is not { } repository
				|| compilation.GetTypeByMetadataName(ServiceDescriptorMetadataName) is null)
			{
				return null;
			}

			// The scanning rule it replaces: a sealed, concrete class; plus what generated code can reference.
			if (!type.IsSealed
				|| type.IsAbstract
				|| type.IsStatic
				|| IsGenericOrFileLocal(type)
				|| !compilation.IsSymbolAccessibleWithin(type, compilation.Assembly)
				|| !type.AllInterfaces.Contains(repository, SymbolEqualityComparer.Default))
			{
				return null;
			}

			EquatableArray<string> interfaces = type.AllInterfaces
				.Where(candidate => !SymbolEqualityComparer.Default.Equals(candidate, repository)
					&& candidate.AllInterfaces.Contains(repository, SymbolEqualityComparer.Default))
				.Select(static candidate => candidate.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))
				.OrderBy(static name => name, StringComparer.Ordinal)
				.ToEquatableArray();

			return interfaces.Length == 0
				? null
				: new RepositoryModel(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), interfaces);
		}

		private static bool IsGenericOrFileLocal(INamedTypeSymbol type)
		{
			for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
			{
				if (current.TypeParameters.Length > 0 || current.IsFileLocal)
				{
					return true;
				}
			}

			return false;
		}
	}
}
