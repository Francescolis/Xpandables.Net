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
using System.Threading;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Data;

public sealed partial class DataQueryArgsGenerator
{
	/// <summary>Turns one marked type declaration into its model.</summary>
	private static class Parser
	{
		private const string InterfaceMetadataName = "System.Data.IDataQueryArgs";

		private static readonly DiagnosticDescriptor _notPartial = new(
			"XDQ001",
			"Argument type must be partial",
			"'{0}' is marked [DataQueryArgs] but is not partial; the generator cannot add members to it",
			"Usage",
			DiagnosticSeverity.Error,
			isEnabledByDefault: true);

		private static readonly DiagnosticDescriptor _unsupportedShape = new(
			"XDQ002",
			"Argument type shape not supported",
			"'{0}' cannot be a [DataQueryArgs] type: {1}",
			"Usage",
			DiagnosticSeverity.Error,
			isEnabledByDefault: true);

		private static readonly DiagnosticDescriptor _intPropertyNotMarkable = new(
			"XDQ003",
			"Int property cannot carry a paging marker",
			"'{0}.{1}' is an int property that is neither a constructor parameter nor settable; passed to Skip/Take/Top/Page it would read 0. Give it a set or init accessor, or a constructor parameter of the same name.",
			"Usage",
			DiagnosticSeverity.Error,
			isEnabledByDefault: true);

			public static ArgsTypeModel? Parse(GeneratorAttributeSyntaxContext ctx, CancellationToken cancellationToken)
		{
			cancellationToken.ThrowIfCancellationRequested();

			if (ctx.TargetSymbol is not INamedTypeSymbol type || ctx.TargetNode is not TypeDeclarationSyntax declaration)
			{
				return null;
			}

			Location location = declaration.Identifier.GetLocation();
			var diagnostics = new List<DiagnosticInfo>();
			string display = type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);

			if (!declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
			{
				diagnostics.Add(DiagnosticInfo.Create(_notPartial, location, display));
			}

			if (type.IsGenericType)
			{
				diagnostics.Add(DiagnosticInfo.Create(_unsupportedShape, location, display, "generic types are not supported"));
			}

			if (type.IsAbstract || type.IsStatic)
			{
				diagnostics.Add(DiagnosticInfo.Create(_unsupportedShape, location, display, "the type must be concrete and instantiable"));
			}

			// Every containing type has to be partial too, or the nested partial cannot be declared.
			var containers = new List<(string Keyword, string Name)>();
			for (INamedTypeSymbol? container = type.ContainingType; container is not null; container = container.ContainingType)
			{
				bool containerPartial = container.DeclaringSyntaxReferences
					.Select(static r => r.GetSyntax())
					.OfType<TypeDeclarationSyntax>()
					.Any(static d => d.Modifiers.Any(SyntaxKind.PartialKeyword));
				if (!containerPartial)
				{
					diagnostics.Add(DiagnosticInfo.Create(_unsupportedShape, location, display, $"containing type '{container.Name}' is not partial"));
				}

				containers.Insert(0, (TypeKeyword(container), container.Name));
			}

			// Slots: public instance readable properties, in declaration order — the one list ReadSlots writes and
			// the registration names, so the indices agree.
			ImmutableArray<IPropertySymbol> slots = [.. type.GetMembers()
				.OfType<IPropertySymbol>()
				.Where(static p => p.DeclaredAccessibility == Accessibility.Public
					&& !p.IsStatic
					&& !p.IsIndexer
					&& p.GetMethod is not null)];

			// The placeholder is built through the constructor with the most parameters; each parameter
			// is matched to a property by name. A property that is neither a parameter nor settable
			// cannot receive a marker.
			IMethodSymbol? constructor = type.InstanceConstructors
				.Where(static c => c.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal && !c.IsStatic)
				.OrderByDescending(static c => c.Parameters.Length)
				.FirstOrDefault();

			if (constructor is null && !type.IsValueType)
			{
				diagnostics.Add(DiagnosticInfo.Create(_unsupportedShape, location, display, "no accessible constructor"));
			}

			ImmutableArray<IParameterSymbol> parameters = constructor?.Parameters ?? [];
			var slotInfos = new List<SlotModel>(slots.Length);

			// The required members the constructor does not set ([SetsRequiredMembers]) are set by the placeholder's
			// object initializer.
			var required = new HashSet<string>(StringComparer.Ordinal);
			if (constructor is null || !RequiredMembers.SetBy(constructor))
			{
				for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
				{
					foreach (ISymbol member in current.GetMembers())
					{
						if (member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true })
						{
							_ = required.Add(member.Name);
						}
					}
				}
			}

			for (int i = 0; i < slots.Length; i++)
			{
				IPropertySymbol property = slots[i];
				bool isInt = property.Type.SpecialType == SpecialType.System_Int32;
				int parameterIndex = -1;
				for (int p = 0; p < parameters.Length; p++)
				{
					if (string.Equals(parameters[p].Name, property.Name, StringComparison.OrdinalIgnoreCase))
					{
						parameterIndex = p;
						break;
					}
				}

				bool settable = property.SetMethod is not null
					&& property.SetMethod.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal;

				if (isInt && parameterIndex < 0 && !settable)
				{
					diagnostics.Add(DiagnosticInfo.Create(_intPropertyNotMarkable, property.Locations.FirstOrDefault() ?? location, display, property.Name));
				}

				// A Nullable<T> value is nullable; a reference type is nullable unless annotated non-null (oblivious counts as
				// nullable); an unconstrained type parameter is neither a value nor a reference type, and counts as nullable.
				bool isNullable = property.Type.IsValueType
					? property.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
					: !property.Type.IsReferenceType || property.NullableAnnotation != NullableAnnotation.NotAnnotated;

				slotInfos.Add(new SlotModel(property.Name, isInt, parameterIndex, settable, isNullable, required.Contains(property.Name)));
			}

			bool declaresReadSlots = type.GetMembers("ReadSlots")
				.OfType<IMethodSymbol>()
				.Any(static m => m.Parameters.Length == 0 && !m.IsStatic);

			INamedTypeSymbol? argsInterface = ctx.SemanticModel.Compilation.GetTypeByMetadataName(InterfaceMetadataName);
			bool implementsInterface = argsInterface is not null
				&& type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, argsInterface));

			EquatableArray<ParameterModel> parameterInfos = parameters
				.Select(static p => new ParameterModel(p.Name, p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)))
				.ToEquatableArray();

			return new ArgsTypeModel(
				HintName: type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", string.Empty).Replace("@", string.Empty).Replace('<', '_').Replace('>', '_'),
				Namespace: type.ContainingNamespace.IsGlobalNamespace ? null : type.ContainingNamespace.ToDisplayString(),
				Containers: containers.Select(static c => new ContainerModel(c.Keyword, c.Name)).ToEquatableArray(),
				Keyword: TypeKeyword(type),
				Name: type.Name,
				FullName: type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
				Slots: slotInfos.ToEquatableArray(),
				Parameters: parameterInfos,
				DeclaresReadSlots: declaresReadSlots,
				ImplementsInterface: implementsInterface,
				Diagnostics: diagnostics.ToEquatableArray(),
				OtherRequiredMembers: required
					.Where(name => !slotInfos.Any(slot => slot.Name == name))
					.OrderBy(static name => name, StringComparer.Ordinal)
					.ToEquatableArray());
		}

		public static string TypeKeyword(INamedTypeSymbol type) => type switch
		{
			{ IsRecord: true, IsValueType: true } => "record struct",
			{ IsRecord: true } => "record",
			{ IsValueType: true } => "struct",
			_ => "class"
		};
	}
}
