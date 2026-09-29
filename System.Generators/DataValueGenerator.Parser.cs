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

public sealed partial class DataValueGenerator
{
	/// <summary>Turns a <c>[DataValue]</c> declaration into value models.</summary>
	private static class Parser
	{
		private static readonly DiagnosticDescriptor _noValue = new(
			"XDV001",
			"Data value has no single scalar value",
			"'{0}' is a data value but has no single scalar value: it needs a public constructor (or static From/Create) with one parameter and a public property of that type",
			"Usage",
			DiagnosticSeverity.Error,
			isEnabledByDefault: true);

		private static readonly DiagnosticDescriptor _unsupportedPrimitive = new(
			"XDV002",
			"Data value primitive is not a column type",
			"'{0}' wraps '{1}', which is not a column type",
			"Usage",
			DiagnosticSeverity.Error,
			isEnabledByDefault: true);

		private static readonly DiagnosticDescriptor _unsupportedType = new(
			"XDV003",
			"Data value type not supported",
			"'{0}' cannot be a data value: {1}",
			"Usage",
			DiagnosticSeverity.Error,
			isEnabledByDefault: true);

		private const string AttributeMetadataName = "System.Data.DataValueAttribute";

		public static EquatableArray<ValueModel> Parse(GeneratorAttributeSyntaxContext context, CancellationToken cancellationToken)
		{
			Compilation compilation = context.SemanticModel.Compilation;
			var models = new List<ValueModel>();

			if (context.TargetSymbol is INamedTypeSymbol type)
			{
				models.Add(ParseType(type, compilation, type.Locations.FirstOrDefault(), cancellationToken));
			}
			else
			{
				// The assembly form: [assembly: DataValue(typeof(T))].
				foreach (AttributeData attribute in context.Attributes)
				{
					if (attribute.ConstructorArguments.Length == 1 && attribute.ConstructorArguments[0].Value is INamedTypeSymbol declared)
					{
						models.Add(ParseType(declared, compilation, attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken).GetLocation(), cancellationToken));
					}
				}
			}

			return models.ToEquatableArray();
		}

		private static ValueModel ParseType(INamedTypeSymbol type, Compilation compilation, Location? location, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();

			string fullName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
			string displayName = fullName.Replace("global::", string.Empty);

			if (Unsupported(type, compilation) is { } reason)
			{
				return Failed(DiagnosticInfo.Create(_unsupportedType, location, displayName, reason));
			}

			if (FindWrap(type, fullName) is not (ITypeSymbol primitive, string parameterName, string wrap)
				|| FindValueProperty(type, primitive, parameterName) is not IPropertySymbol property)
			{
				return Failed(DiagnosticInfo.Create(_noValue, location, displayName));
			}

			if (!ColumnTypes.IsValuePrimitive(primitive) || IsDataValue(primitive))
			{
				return Failed(DiagnosticInfo.Create(_unsupportedPrimitive, location, displayName, primitive.ToDisplayString()));
			}

			return new ValueModel(fullName, primitive.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), wrap, property.Name, default);

			ValueModel Failed(DiagnosticInfo diagnostic) => new(fullName, string.Empty, string.Empty, string.Empty, new[] { diagnostic }.ToEquatableArray());
		}

		/// <summary>
		/// Finds how a value is created from its primitive: the single public one-parameter constructor, else a single public
		/// static <c>From</c>/<c>Create</c> method taking one parameter and returning the type.
		/// </summary>
		private static (ITypeSymbol Primitive, string ParameterName, string Wrap)? FindWrap(INamedTypeSymbol type, string fullName)
		{
			IMethodSymbol[] constructors = [.. type.InstanceConstructors.Where(static constructor =>
				constructor.DeclaredAccessibility == Accessibility.Public && constructor.Parameters.Length == 1)];
			if (constructors.Length == 1)
			{
				IParameterSymbol parameter = constructors[0].Parameters[0];
				return (parameter.Type, parameter.Name, $"new {fullName}(primitive)");
			}

			if (constructors.Length > 1)
			{
				return null;
			}

			IMethodSymbol[] factories = [.. type.GetMembers()
				.OfType<IMethodSymbol>()
				.Where(method => method.IsStatic
					&& method.DeclaredAccessibility == Accessibility.Public
					&& method.Name is "From" or "Create"
					&& method.Parameters.Length == 1
					&& SymbolEqualityComparer.Default.Equals(method.ReturnType, type))];
			if (factories.Length != 1)
			{
				return null;
			}

			IParameterSymbol factoryParameter = factories[0].Parameters[0];
			return (factoryParameter.Type, factoryParameter.Name, $"{fullName}.{factories[0].Name}(primitive)");
		}

		/// <summary>Finds the public readable property holding the primitive, preferring the one named like the parameter.</summary>
		private static IPropertySymbol? FindValueProperty(INamedTypeSymbol type, ITypeSymbol primitive, string parameterName)
		{
			IPropertySymbol[] candidates = [.. type.GetMembers()
				.OfType<IPropertySymbol>()
				.Where(property => !property.IsStatic
					&& !property.IsIndexer
					&& property.DeclaredAccessibility == Accessibility.Public
					&& property.GetMethod is { DeclaredAccessibility: Accessibility.Public }
					&& SymbolEqualityComparer.Default.Equals(property.Type, primitive))];

			return candidates.FirstOrDefault(property => string.Equals(property.Name, parameterName, StringComparison.OrdinalIgnoreCase))
				?? (candidates.Length == 1 ? candidates[0] : null);
		}

		private static bool IsDataValue(ITypeSymbol type) =>
			type.GetAttributes().Any(static attribute => attribute.AttributeClass?.ToDisplayString() == AttributeMetadataName);

		private static string? Unsupported(INamedTypeSymbol type, Compilation compilation)
		{
			if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct))
			{
				return "it must be a class or a struct";
			}

			for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
			{
				if (current.IsGenericType)
				{
					return "generic types are not supported";
				}
			}

			if (type.IsAbstract || type.IsStatic)
			{
				return "the type must be concrete and instantiable";
			}

			return type.IsFileLocal || !compilation.IsSymbolAccessibleWithin(type, compilation.Assembly)
				? "generated code in its assembly cannot access it"
				: null;
		}
	}
}
