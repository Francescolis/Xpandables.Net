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

namespace System.Optionals;

public sealed partial class OptionalJsonConverterGenerator
{
	/// <summary>Turns an <c>Optional&lt;T&gt;</c> reference into the value type to register.</summary>
	private static class Parser
	{
		private static readonly DiagnosticDescriptor _inaccessible = new(
			"XOJ001",
			"Optional<T> converter cannot be generated",
			"'Optional<{0}>' gets no generated JSON converter: generated code cannot access '{0}'",
			"Usage",
			DiagnosticSeverity.Warning,
			isEnabledByDefault: true);

		// The value types OptionalJsonConverterFactory builds itself.
		private static readonly HashSet<string> _builtIns = new(StringComparer.Ordinal)
		{
			"int", "long", "short", "float", "double", "decimal", "ushort", "byte", "bool",
			"global::System.DateTime", "global::System.DateTimeOffset", "global::System.Guid",
		};

		public static OptionalTypeModel? Parse(GeneratorSyntaxContext context, CancellationToken cancellationToken)
		{
			// The registrations call OptionalJsonConverters: without it (an Optional<T> from another package) there is
			// nothing to register with.
			if (context.SemanticModel.Compilation.GetTypeByMetadataName("System.Optionals.OptionalJsonConverters") is null)
			{
				return null;
			}

			ISymbol? symbol = context.SemanticModel.GetSymbolInfo(context.Node, cancellationToken).Symbol
				?? context.SemanticModel.GetTypeInfo(context.Node, cancellationToken).Type;
			// typeof(Optional<>) names the unbound type: its argument is an error type, not a value type to register.
			if (symbol is not INamedTypeSymbol { TypeArguments.Length: 1, IsUnboundGenericType: false } optional
				|| optional.OriginalDefinition.ToDisplayString() != "System.Optionals.Optional<T>")
			{
				return null;
			}

			ITypeSymbol value = optional.TypeArguments[0];
			if (ContainsTypeParameter(value))
			{
				return null;
			}

			string name = value.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
			if (_builtIns.Contains(name))
			{
				return null;
			}

			Compilation compilation = context.SemanticModel.Compilation;
			if (!IsReachable(value, compilation))
			{
				return new OptionalTypeModel(
					string.Empty,
					new[] { DiagnosticInfo.Create(_inaccessible, context.Node.GetLocation(), value.ToDisplayString()) }.ToEquatableArray());
			}

			return new OptionalTypeModel(name, default);
		}

		// A type nested in an open generic type (Box<T>.Node) carries its container's type parameter too.
		private static bool ContainsTypeParameter(ITypeSymbol type) => type switch
		{
			ITypeParameterSymbol or IErrorTypeSymbol => true,
			IArrayTypeSymbol array => ContainsTypeParameter(array.ElementType),
			INamedTypeSymbol named => named.TypeArguments.Any(ContainsTypeParameter)
				|| (named.ContainingType is { } container && ContainsTypeParameter(container)),
			_ => false,
		};

		// Generated code in the compilation's assembly must name the type and every type argument in it.
		private static bool IsReachable(ITypeSymbol type, Compilation compilation) => type switch
		{
			IArrayTypeSymbol array => IsReachable(array.ElementType, compilation),
			INamedTypeSymbol named => !IsFileLocal(named)
				&& compilation.IsSymbolAccessibleWithin(named, compilation.Assembly)
				&& named.TypeArguments.All(argument => IsReachable(argument, compilation)),
			_ => true,
		};

		// Only a top-level type carries the file modifier: a type nested in a file-local type is as unreachable.
		private static bool IsFileLocal(INamedTypeSymbol type)
		{
			for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
			{
				if (current.IsFileLocal)
				{
					return true;
				}
			}

			return false;
		}
	}
}
