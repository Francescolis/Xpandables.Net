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
using System.Globalization;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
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
public sealed class DataQueryArgsGenerator : IIncrementalGenerator
{
	private const string AttributeMetadataName = "System.Data.DataQueryArgsAttribute";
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

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<ArgsTypeInfo?> types = context.SyntaxProvider.ForAttributeWithMetadataName(
			AttributeMetadataName,
			static (node, _) => node is TypeDeclarationSyntax,
			static (ctx, _) => Analyze(ctx));

		context.RegisterSourceOutput(types, static (spc, info) =>
		{
			if (info is null)
			{
				return;
			}

			foreach (Diagnostic diagnostic in info.Diagnostics)
			{
				spc.ReportDiagnostic(diagnostic);
			}

			if (info.Diagnostics.Any(static d => d.Severity == DiagnosticSeverity.Error))
			{
				return;
			}

			spc.AddSource($"{info.HintName}.DataQueryArgs.g.cs", Emit(info));
		});
	}

	private static ArgsTypeInfo? Analyze(GeneratorAttributeSyntaxContext ctx)
	{
		if (ctx.TargetSymbol is not INamedTypeSymbol type || ctx.TargetNode is not TypeDeclarationSyntax declaration)
		{
			return null;
		}

		Location location = declaration.Identifier.GetLocation();
		ImmutableArray<Diagnostic>.Builder diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
		string display = type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);

		if (!declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
		{
			diagnostics.Add(Diagnostic.Create(_notPartial, location, display));
		}

		if (type.IsGenericType)
		{
			diagnostics.Add(Diagnostic.Create(_unsupportedShape, location, display, "generic types are not supported"));
		}

		if (type.IsAbstract || type.IsStatic)
		{
			diagnostics.Add(Diagnostic.Create(_unsupportedShape, location, display, "the type must be concrete and instantiable"));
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
				diagnostics.Add(Diagnostic.Create(_unsupportedShape, location, display, $"containing type '{container.Name}' is not partial"));
			}

			containers.Insert(0, (TypeKeyword(container), container.Name));
		}

		// Slots: public instance readable properties, in declaration order — the same list the
		// run-time side derives from reflection, so the indices agree.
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
			diagnostics.Add(Diagnostic.Create(_unsupportedShape, location, display, "no accessible constructor"));
		}

		ImmutableArray<IParameterSymbol> parameters = constructor?.Parameters ?? [];
		ImmutableArray<SlotInfo>.Builder slotInfos = ImmutableArray.CreateBuilder<SlotInfo>(slots.Length);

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
				diagnostics.Add(Diagnostic.Create(_intPropertyNotMarkable, property.Locations.FirstOrDefault() ?? location, display, property.Name));
			}

			slotInfos.Add(new SlotInfo(property.Name, isInt, parameterIndex, settable));
		}

		bool declaresReadSlots = type.GetMembers("ReadSlots")
			.OfType<IMethodSymbol>()
			.Any(static m => m.Parameters.Length == 0 && !m.IsStatic);

		INamedTypeSymbol? argsInterface = ctx.SemanticModel.Compilation.GetTypeByMetadataName(InterfaceMetadataName);
		bool implementsInterface = argsInterface is not null
			&& type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, argsInterface));

		var parameterInfos = parameters
			.Select(static p => new ParameterInfo(p.Name, p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)))
			.ToImmutableArray();

		return new ArgsTypeInfo(
			HintName: type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", string.Empty).Replace('<', '_').Replace('>', '_'),
			Namespace: type.ContainingNamespace.IsGlobalNamespace ? null : type.ContainingNamespace.ToDisplayString(),
			Containers: [.. containers],
			Keyword: TypeKeyword(type),
			Name: type.Name,
			FullName: type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
			Slots: slotInfos.ToImmutable(),
			Parameters: parameterInfos,
			DeclaresReadSlots: declaresReadSlots,
			ImplementsInterface: implementsInterface,
			Diagnostics: diagnostics.ToImmutable());
	}

	private static string TypeKeyword(INamedTypeSymbol type) => type switch
	{
		{ IsRecord: true, IsValueType: true } => "record struct",
		{ IsRecord: true } => "record",
		{ IsValueType: true } => "struct",
		_ => "class"
	};

	private static string Emit(ArgsTypeInfo info)
	{
		var sb = new StringBuilder();
		sb.AppendLine("// <auto-generated/>");
		sb.AppendLine("#nullable enable");
		sb.AppendLine();

		int indent = 0;
		if (info.Namespace is not null)
		{
			sb.Append("namespace ").Append(info.Namespace).AppendLine();
			sb.AppendLine("{");
			indent++;
		}

		foreach ((string keyword, string name) in info.Containers)
		{
			Indent(sb, indent).Append("partial ").Append(keyword).Append(' ').AppendLine(name);
			Indent(sb, indent).AppendLine("{");
			indent++;
		}

		Indent(sb, indent).Append("partial ").Append(info.Keyword).Append(' ').Append(info.Name);
		if (!info.ImplementsInterface)
		{
			sb.Append(" : global::System.Data.IDataQueryArgs");
		}

		sb.AppendLine();
		Indent(sb, indent).AppendLine("{");
		indent++;

		if (!info.DeclaresReadSlots)
		{
			Indent(sb, indent).AppendLine("/// <summary>Returns the argument slots, one per public property in declaration order.</summary>");
			Indent(sb, indent).Append("public object?[] ReadSlots() => new object?[] { ");
			sb.Append(string.Join(", ", info.Slots.Select(static s => s.Name)));
			sb.AppendLine(" };");
			sb.AppendLine();
		}

		Indent(sb, indent).AppendLine("/// <summary>Registers the slot order and the placeholder factory the compiled-query machinery relies on.</summary>");
		Indent(sb, indent).AppendLine("[global::System.Runtime.CompilerServices.ModuleInitializer]");
		Indent(sb, indent).AppendLine("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
		Indent(sb, indent).AppendLine("internal static void RegisterDataQueryArgs() =>");
		Indent(sb, indent + 1).Append("global::System.Data.DataQueryArgs.Register<").Append(info.FullName).AppendLine(">(static () =>");
		Indent(sb, indent + 2).Append("new ").Append(info.FullName).Append('(');

		// Constructor arguments, in parameter order: the marker of the matching int slot, default otherwise.
		var arguments = new string[info.Parameters.Length];
		for (int p = 0; p < arguments.Length; p++)
		{
			SlotInfo? slot = null;
			int slotIndex = -1;
			for (int i = 0; i < info.Slots.Length; i++)
			{
				if (info.Slots[i].ParameterIndex == p)
				{
					slot = info.Slots[i];
					slotIndex = i;
					break;
				}
			}

			arguments[p] = slot is { IsInt: true }
				? $"global::System.Data.DataQueryArgs.PagingMarker({slotIndex.ToString(CultureInfo.InvariantCulture)})"
				: "default!";
		}

		sb.Append(string.Join(", ", arguments)).Append(')');

		// Int slots that are not constructor parameters but have a setter: object initializer.
		string[] initializers = [.. info.Slots
			.Select(static (s, i) => (Slot: s, Index: i))
			.Where(static x => x.Slot.IsInt && x.Slot.ParameterIndex < 0 && x.Slot.Settable)
			.Select(static x => $"{x.Slot.Name} = global::System.Data.DataQueryArgs.PagingMarker({x.Index.ToString(CultureInfo.InvariantCulture)})")];

		if (initializers.Length > 0)
		{
			sb.Append(" { ").Append(string.Join(", ", initializers)).Append(" }");
		}

		sb.AppendLine(",");
		Indent(sb, indent + 2).Append(string.Join(", ", info.Slots.Select(static s => $"\"{s.Name}\""))).AppendLine(");");

		indent--;
		Indent(sb, indent).AppendLine("}");

		for (int i = 0; i < info.Containers.Length; i++)
		{
			indent--;
			Indent(sb, indent).AppendLine("}");
		}

		if (info.Namespace is not null)
		{
			sb.AppendLine("}");
		}

		return sb.ToString();
	}

	private static StringBuilder Indent(StringBuilder sb, int level) => sb.Append(' ', level * 4);

	private sealed record ArgsTypeInfo(
		string HintName,
		string? Namespace,
		ImmutableArray<(string Keyword, string Name)> Containers,
		string Keyword,
		string Name,
		string FullName,
		ImmutableArray<SlotInfo> Slots,
		ImmutableArray<ParameterInfo> Parameters,
		bool DeclaresReadSlots,
		bool ImplementsInterface,
		ImmutableArray<Diagnostic> Diagnostics);

	private sealed record SlotInfo(string Name, bool IsInt, int ParameterIndex, bool Settable);

	private sealed record ParameterInfo(string Name, string Type);
}
