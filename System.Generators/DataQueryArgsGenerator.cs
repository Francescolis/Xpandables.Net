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
using System.Globalization;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using System.Generators;

namespace System.Data;

/// <summary>
/// Incremental source generator for types marked <c>[System.Data.DataQueryArgs]</c>: implements
/// <c>IDataQueryArgs&lt;T&gt;</c> — <c>ReadSlots()</c> listing the public properties in declaration order, a static
/// <c>CreatePlaceholder()</c> that calls the real constructor with the paging markers in place, and the static
/// <c>SlotNames</c> — and registers the type from a module initializer. The compiled-query machinery discovers
/// nothing about the type at run time.
/// </summary>
/// <remarks>
/// The pipeline holds only value-equatable models (<see cref="EquatableArray{T}"/>, records of strings and numbers,
/// <see cref="DiagnosticInfo"/>): an edit that does not change a [DataQueryArgs] type leaves every step cached.
/// Diagnostics are reported from their own output, apart from the source.
/// </remarks>
[Generator]
public sealed class DataQueryArgsGenerator : IIncrementalGenerator
{
	private const string AttributeMetadataName = "System.Data.DataQueryArgsAttribute";
	private const string InterfaceMetadataName = "System.Data.IDataQueryArgs";
	private const string GenericInterfaceMetadataName = "System.Data.IDataQueryArgs`1";

	/// <summary>The largest number of argument slots a compiled query supports (<c>DataQueryArgs.MaxArity</c>).</summary>
	private const int MaxArity = 64;

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<AnalysisResult> results = context.SyntaxProvider
			.ForAttributeWithMetadataName(
				AttributeMetadataName,
				static (node, _) => node is TypeDeclarationSyntax,
				static (ctx, cancellationToken) => Analyze(ctx, cancellationToken))
			.WithTrackingName(TrackingNames.Analysis);

		context.RegisterSourceOutput(
			results.Select(static (result, _) => result.Diagnostics).WithTrackingName(TrackingNames.Diagnostics),
			static (spc, diagnostics) =>
			{
				foreach (DiagnosticInfo diagnostic in diagnostics)
				{
					spc.ReportDiagnostic(diagnostic.ToDiagnostic());
				}
			});

		context.RegisterSourceOutput(
			results
				.Where(static result => result.Model is not null)
				.Select(static (result, _) => result.Model!)
				.WithTrackingName(TrackingNames.Model),
			static (spc, model) => spc.AddSource(model.HintName, Emit(model)));
	}

	/// <summary>The tracking names of the pipeline steps, for the caching tests.</summary>
	public static class TrackingNames
	{
		/// <summary>The analysis of a [DataQueryArgs] type.</summary>
		public const string Analysis = "DataQueryArgs.Analysis";

		/// <summary>The diagnostics of the analysis.</summary>
		public const string Diagnostics = "DataQueryArgs.Diagnostics";

		/// <summary>The model the source is emitted from.</summary>
		public const string Model = "DataQueryArgs.Model";
	}

	private static AnalysisResult Analyze(GeneratorAttributeSyntaxContext ctx, CancellationToken cancellationToken)
	{
		if (ctx.TargetSymbol is not INamedTypeSymbol type || ctx.TargetNode is not TypeDeclarationSyntax declaration)
		{
			return new AnalysisResult(null, EquatableArray<DiagnosticInfo>.Empty);
		}

		Location location = declaration.Identifier.GetLocation();
		var diagnostics = new List<DiagnosticInfo>();
		string display = type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);

		if (!declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
		{
			diagnostics.Add(DiagnosticInfo.Create(DiagnosticDescriptors.DataQueryArgsNotPartial, location, display));
		}

		if (type.IsGenericType)
		{
			diagnostics.Add(DiagnosticInfo.Create(DiagnosticDescriptors.DataQueryArgsUnsupportedShape, location, display, "generic types are not supported"));
		}

		if (type.IsAbstract || type.IsStatic)
		{
			diagnostics.Add(DiagnosticInfo.Create(DiagnosticDescriptors.DataQueryArgsUnsupportedShape, location, display, "the type must be concrete and instantiable"));
		}

		// Every containing type has to be partial too, or the nested partial cannot be declared.
		var containers = new List<ContainerInfo>();
		for (INamedTypeSymbol? container = type.ContainingType; container is not null; container = container.ContainingType)
		{
			bool containerPartial = container.DeclaringSyntaxReferences
				.Select(r => r.GetSyntax(cancellationToken))
				.OfType<TypeDeclarationSyntax>()
				.Any(static d => d.Modifiers.Any(SyntaxKind.PartialKeyword));
			if (!containerPartial)
			{
				diagnostics.Add(DiagnosticInfo.Create(DiagnosticDescriptors.DataQueryArgsUnsupportedShape, location, display, $"containing type '{container.Name}' is not partial"));
			}

			containers.Insert(0, new ContainerInfo(TypeKeyword(container), container.Name));
		}

		// Slots: public instance readable properties, in declaration order — the same list the run-time side
		// reads, so the indices agree.
		IPropertySymbol[] slots = [.. type.GetMembers()
			.OfType<IPropertySymbol>()
			.Where(static p => p.DeclaredAccessibility == Accessibility.Public
				&& !p.IsStatic
				&& !p.IsIndexer
				&& p.GetMethod is not null)];

		if (slots.Length > MaxArity)
		{
			// Checked at compile time: the run-time check threw from the module initializer, before Main.
			diagnostics.Add(DiagnosticInfo.Create(
				DiagnosticDescriptors.DataQueryArgsTooManySlots,
				location,
				display,
				slots.Length.ToString(CultureInfo.InvariantCulture),
				MaxArity.ToString(CultureInfo.InvariantCulture)));
		}

		// The placeholder is built through the constructor with the most parameters; each parameter is matched
		// to a property by name. A property that is neither a parameter nor settable cannot receive a marker.
		IMethodSymbol? constructor = type.InstanceConstructors
			.Where(static c => c.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal && !c.IsStatic)
			.OrderByDescending(static c => c.Parameters.Length)
			.FirstOrDefault();

		if (constructor is null && !type.IsValueType)
		{
			diagnostics.Add(DiagnosticInfo.Create(DiagnosticDescriptors.DataQueryArgsUnsupportedShape, location, display, "no accessible constructor"));
		}

		IParameterSymbol[] parameters = [.. constructor?.Parameters ?? []];
		var slotInfos = new SlotInfo[slots.Length];

		for (int i = 0; i < slots.Length; i++)
		{
			IPropertySymbol property = slots[i];
			bool isInt = property.Type.SpecialType == SpecialType.System_Int32;
			int parameterIndex = Array.FindIndex(parameters, p => string.Equals(p.Name, property.Name, StringComparison.OrdinalIgnoreCase));

			bool settable = property.SetMethod is not null
				&& property.SetMethod.DeclaredAccessibility is Accessibility.Public or Accessibility.Internal;

			if (isInt && parameterIndex < 0 && !settable)
			{
				diagnostics.Add(DiagnosticInfo.Create(
					DiagnosticDescriptors.DataQueryArgsIntPropertyNotMarkable,
					property.Locations.FirstOrDefault() ?? location,
					display,
					property.Name));
			}

			slotInfos[i] = new SlotInfo(property.Name, isInt, parameterIndex, settable);
		}

		EquatableArray<DiagnosticInfo> diagnosticArray = diagnostics.ToEquatableArray();

		if (diagnostics.Any(static d => d.Descriptor.DefaultSeverity == DiagnosticSeverity.Error))
		{
			return new AnalysisResult(null, diagnosticArray);
		}

		bool declaresReadSlots = type.GetMembers("ReadSlots")
			.OfType<IMethodSymbol>()
			.Any(static m => m.Parameters.Length == 0 && !m.IsStatic);

		// The generator ships in its own package: against a System.Data older than 10.1 there is no
		// IDataQueryArgs<TSelf>, and the type is registered with a placeholder factory as before.
		Compilation compilation = ctx.SemanticModel.Compilation;
		INamedTypeSymbol? genericInterface = compilation.GetTypeByMetadataName(GenericInterfaceMetadataName);
		INamedTypeSymbol? plainInterface = compilation.GetTypeByMetadataName(InterfaceMetadataName);
		bool implementsInterface = genericInterface is not null
			? type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, genericInterface))
			: plainInterface is not null && type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, plainInterface));

		var model = new ArgsModel(
			HintName: NameHelpers.HintName(type, "DataQueryArgs"),
			Namespace: type.ContainingNamespace.IsGlobalNamespace ? null : type.ContainingNamespace.ToDisplayString(),
			Containers: containers.ToEquatableArray(),
			Keyword: TypeKeyword(type),
			Name: type.Name,
			FullName: NameHelpers.FullyQualified(type),
			Slots: new EquatableArray<SlotInfo>(slotInfos),
			ParameterCount: parameters.Length,
			DeclaresReadSlots: declaresReadSlots,
			UsesStaticContract: genericInterface is not null,
			ImplementsInterface: implementsInterface);

		return new AnalysisResult(model, diagnosticArray);
	}

	private static string TypeKeyword(INamedTypeSymbol type) => type switch
	{
		{ IsRecord: true, IsValueType: true } => "record struct",
		{ IsRecord: true } => "record",
		{ IsValueType: true } => "struct",
		_ => "class"
	};

	private static string Emit(ArgsModel model)
	{
		var writer = new SourceWriter();
		string contract = model.UsesStaticContract
			? $"global::System.Data.IDataQueryArgs<{model.FullName}>"
			: "global::System.Data.IDataQueryArgs";
		string slotNames = string.Join(", ", model.Slots.Select(static s => $"\"{s.Name}\""));

		if (model.Namespace is not null)
		{
			writer.Open($"namespace {model.Namespace}");
		}

		foreach (ContainerInfo container in model.Containers)
		{
			writer.Open($"partial {container.Keyword} {container.Name}");
		}

		writer.Open(model.ImplementsInterface
			? $"partial {model.Keyword} {model.Name}"
			: $"partial {model.Keyword} {model.Name} : {contract}");

		if (model.UsesStaticContract)
		{
			writer.Line($"private static readonly string[] __XpDataQueryArgsSlotNames = new string[] {{ {slotNames} }};");
			writer.Line();
		}

		if (!model.DeclaresReadSlots)
		{
			writer.Line("/// <summary>Returns the argument slots, one per public property in declaration order.</summary>");
			writer.Line("public object?[] ReadSlots() => new object?[] { " + string.Join(", ", model.Slots.Select(static s => s.Name)) + " };");
			writer.Line();
		}

		if (model.UsesStaticContract)
		{
			writer.Line($"static {model.FullName} {contract}.CreatePlaceholder() =>");
			writer.Indent().Line(PlaceholderExpression(model) + ";").Outdent();
			writer.Line();
			writer.Line($"static global::System.Collections.Generic.IReadOnlyList<string> {contract}.SlotNames => __XpDataQueryArgsSlotNames;");
			writer.Line();
		}

		writer.Line("/// <summary>Registers the type for the compiled-query code that only knows it as a Type.</summary>");
		writer.Line("[global::System.Runtime.CompilerServices.ModuleInitializer]");
		writer.Line("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
		if (model.UsesStaticContract)
		{
			writer.Line($"internal static void RegisterDataQueryArgs() => global::System.Data.DataQueryArgs.Register<{model.FullName}>();");
		}
		else
		{
			writer.Line("internal static void RegisterDataQueryArgs() =>");
			writer.Indent()
				.Line($"global::System.Data.DataQueryArgs.Register<{model.FullName}>(static () => {PlaceholderExpression(model)}, {slotNames});")
				.Outdent();
		}

		writer.Close();

		for (int i = 0; i < model.Containers.Count; i++)
		{
			writer.Close();
		}

		if (model.Namespace is not null)
		{
			writer.Close();
		}

		return writer.ToString();
	}

	/// <summary>
	/// <c>new T(...)</c>: the marker of the matching int slot for each constructor parameter, the default otherwise,
	/// then an initializer for the settable int slots that are not constructor parameters.
	/// </summary>
	private static string PlaceholderExpression(ArgsModel model)
	{
		var arguments = new string[model.ParameterCount];
		for (int p = 0; p < arguments.Length; p++)
		{
			int slotIndex = -1;
			for (int i = 0; i < model.Slots.Count; i++)
			{
				if (model.Slots[i].ParameterIndex == p)
				{
					slotIndex = i;
					break;
				}
			}

			arguments[p] = slotIndex >= 0 && model.Slots[slotIndex].IsInt
				? Marker(slotIndex)
				: "default!";
		}

		string expression = $"new {model.FullName}({string.Join(", ", arguments)})";

		string[] initializers = [.. model.Slots
			.Select(static (s, i) => (Slot: s, Index: i))
			.Where(static x => x.Slot.IsInt && x.Slot.ParameterIndex < 0 && x.Slot.Settable)
			.Select(static x => $"{x.Slot.Name} = {Marker(x.Index)}")];

		return initializers.Length > 0
			? $"{expression} {{ {string.Join(", ", initializers)} }}"
			: expression;
	}

	private static string Marker(int index) =>
		$"global::System.Data.DataQueryArgs.PagingMarker({index.ToString(CultureInfo.InvariantCulture)})";

	private sealed record AnalysisResult(ArgsModel? Model, EquatableArray<DiagnosticInfo> Diagnostics);

	private sealed record ArgsModel(
		string HintName,
		string? Namespace,
		EquatableArray<ContainerInfo> Containers,
		string Keyword,
		string Name,
		string FullName,
		EquatableArray<SlotInfo> Slots,
		int ParameterCount,
		bool DeclaresReadSlots,
		bool UsesStaticContract,
		bool ImplementsInterface);

	private sealed record ContainerInfo(string Keyword, string Name);

	private sealed record SlotInfo(string Name, bool IsInt, int ParameterIndex, bool Settable);
}
