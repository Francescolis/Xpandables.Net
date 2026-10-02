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
using System.Globalization;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace System.Events;

/// <summary>
/// Generates, for an assembly that declares event consumers, one registration method
/// <c>System.Events.Generated.{Assembly}EventConsumerRegistrations.AddX{Assembly}EventConsumers(IServiceCollection)</c>
/// that registers every consumer with closed types, so that event consumption works under Native AOT.
/// </summary>
/// <remarks>
/// <para>Each accessible, non-abstract class implementing <c>IEventConsumer&lt;TEvent&gt;</c> is registered once per
/// implemented interface: through <c>AddXInboxEventConsumer&lt;TEvent, TConsumer&gt;()</c> when <c>TEvent</c> is an
/// integration event and the class implements <c>IInboxConsumer</c>, else through
/// <c>AddXEventConsumer&lt;TEvent, TConsumer&gt;(services, null)</c>. A generic consumer whose only type parameter is the event is closed
/// over every concrete, accessible event type of the assembly that satisfies its constraints.</para>
/// <para>Nothing is generated without the <c>System.Events</c> contracts, nor in the assembly that declares them.</para>
/// </remarks>
[Generator]
public sealed class EventConsumerRegistrationGenerator : IIncrementalGenerator
{
	/// <summary>The tracking name of the step that turns one type declaration into its model.</summary>
	internal const string TypesStep = "EventConsumerTypes";

	private const string ConsumerMetadataName = "System.Events.IEventConsumer`1";
	private const string EventMetadataName = "System.Events.IEvent";
	private const string IntegrationEventMetadataName = "System.Events.IntegrationEvents.IIntegrationEvent";
	private const string InboxConsumerMetadataName = "System.Events.IntegrationEvents.IInboxConsumer";
	private const string Extensions = "global::Microsoft.Extensions.DependencyInjection.IEventExtensions";
	private const string ServiceCollection = "global::Microsoft.Extensions.DependencyInjection.IServiceCollection";

	private static readonly SymbolDisplayFormat NameFormat = SymbolDisplayFormat.FullyQualifiedFormat;
	private static readonly SymbolDisplayFormat DefinitionFormat =
		SymbolDisplayFormat.FullyQualifiedFormat.WithGenericsOptions(SymbolDisplayGenericsOptions.None);

	private static readonly DiagnosticDescriptor InaccessibleConsumer = new(
		"XEC001",
		"Event consumer cannot be referenced by generated code",
		"'{0}' cannot be referenced by the generated registration and is not registered: {1}",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor UnmatchedOpenConsumer = new(
		"XEC002",
		"Open-generic event consumer matches no event",
		"'{0}' is not registered: no event of this assembly satisfies its constraints, or its type parameters are not just the event",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<TypeModel> types = context.SyntaxProvider
			.CreateSyntaxProvider(
				static (node, _) => IsCandidate(node),
				static (syntax, cancellationToken) => Parse(syntax, cancellationToken))
			.Where(static model => model is not null)
			.Select(static (model, _) => model!)
			.WithTrackingName(TypesStep);

		IncrementalValueProvider<(string Name, EquatableArray<string> Colliding)> assembly = context.CompilationProvider
			.Select(static (compilation, cancellationToken) =>
			{
				string name = compilation.AssemblyName ?? "Assembly";
				return (name, GeneratedNames.Colliding(compilation, MetadataName(name), cancellationToken));
			});

		context.RegisterSourceOutput(
			types.Collect().Combine(assembly),
			static (sourceContext, input) => Emit(sourceContext, input.Right.Name, input.Right.Colliding, input.Left));
	}

	private static string MetadataName(string assemblyName) =>
		"System.Events.Generated." + Identifiers.Assembly(assemblyName) + "EventConsumerRegistrations";

	private static bool IsCandidate(SyntaxNode node) =>
		node switch
		{
			ClassDeclarationSyntax { BaseList: not null } => true,
			RecordDeclarationSyntax { BaseList: not null } record => !record.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword),
			_ => false,
		};

	private static TypeModel? Parse(GeneratorSyntaxContext context, CancellationToken cancellationToken)
	{
		Compilation compilation = context.SemanticModel.Compilation;

		// Without the contracts (Xpandables.Events not referenced) nothing is a consumer; the assembly that declares
		// them registers nothing.
		if (compilation.GetTypeByMetadataName(ConsumerMetadataName) is not { } consumerContract
			|| SymbolEqualityComparer.Default.Equals(consumerContract.ContainingAssembly, compilation.Assembly))
		{
			return null;
		}

		if (context.SemanticModel.GetDeclaredSymbol(context.Node, cancellationToken) is not INamedTypeSymbol { TypeKind: TypeKind.Class, IsAbstract: false, IsStatic: false } type)
		{
			return null;
		}

		// A partial type is parsed once, from its first declaration that the syntax filter passes.
		ImmutableArray<SyntaxReference> declarations = type.DeclaringSyntaxReferences;
		if (declarations.Length > 1
			&& declarations.Select(declaration => declaration.GetSyntax(cancellationToken)).First(IsCandidate) != context.Node)
		{
			return null;
		}

		INamedTypeSymbol? eventContract = compilation.GetTypeByMetadataName(EventMetadataName);
		INamedTypeSymbol? integrationContract = compilation.GetTypeByMetadataName(IntegrationEventMetadataName);
		INamedTypeSymbol? inboxContract = compilation.GetTypeByMetadataName(InboxConsumerMetadataName);
		bool accessible = IsAccessible(type);

		bool errorObsolete = Usage.IsErrorObsolete(type);
		EventModel? @event = eventContract is not null && accessible && !errorObsolete && !type.IsGenericType && Implements(type, eventContract)
			? new EventModel(
				type.ToDisplayString(NameFormat),
				Supertypes(type).ToEquatableArray(),
				RequiredMembers.SatisfiesNew(type),
				integrationContract is not null && Implements(type, integrationContract),
				Usage.SuppressedIds(type))
			: null;

		INamedTypeSymbol[] consumed = [.. type.AllInterfaces.Where(contract => SymbolEqualityComparer.Default.Equals(contract.OriginalDefinition, consumerContract))];
		if (consumed.Length == 0)
		{
			return @event is null ? null : new TypeModel(@event, null, null);
		}

		string name = type.ToDisplayString(NameFormat);
		string? hiddenReason =
			type.ContainingType?.IsGenericType ?? false ? "it is nested in a generic type; move it out"
			: !accessible ? "make it internal or public"
			: errorObsolete ? "it is [Obsolete] as an error, which generated code cannot reference"
			: consumed.Any(contract => Usage.IsErrorObsolete(contract.TypeArguments[0])) ? "its event type is [Obsolete] as an error"
			: consumed.Any(contract => contract.TypeArguments[0] is not ITypeParameterSymbol
				&& !compilation.IsSymbolAccessibleWithin(contract.TypeArguments[0], compilation.Assembly))
				? "its event type cannot be referenced by generated code (private, protected, or internal to another assembly)"
			: null;
		if (hiddenReason is not null)
		{
			return new TypeModel(@event, null, DiagnosticInfo.Create(InaccessibleConsumer, type.Locations.FirstOrDefault(), name, hiddenReason));
		}

		EquatableArray<string> suppressed = Usage.SuppressedIds(type);

		bool inbox = inboxContract is not null && Implements(type, inboxContract);
		LocationInfo? location = LocationInfo.From(type.Locations.FirstOrDefault());

		if (type.TypeParameters.Length > 0)
		{
			// Only C<TEvent> : IEventConsumer<TEvent> can be closed by the generator.
			if (type.TypeParameters.Length != 1
				|| consumed.Length != 1
				|| !SymbolEqualityComparer.Default.Equals(consumed[0].TypeArguments[0], type.TypeParameters[0]))
			{
				return new TypeModel(@event, null, DiagnosticInfo.Create(UnmatchedOpenConsumer, type.Locations.FirstOrDefault(), name));
			}

			ITypeParameterSymbol parameter = type.TypeParameters[0];
			var open = new OpenConsumer(
				type.ToDisplayString(DefinitionFormat),
				parameter.ConstraintTypes.Select(constraint => ConstraintTemplate(constraint, parameter)).ToEquatableArray(),
				parameter.HasConstructorConstraint,
				parameter.HasValueTypeConstraint);
			return new TypeModel(@event, new ConsumerModel(name, inbox, default, open, location, suppressed), null);
		}

		EquatableArray<ConsumedEvent> events = consumed
			.Select(contract => new ConsumedEvent(
				contract.TypeArguments[0].ToDisplayString(NameFormat),
				integrationContract is not null && Implements(contract.TypeArguments[0], integrationContract),
				Usage.SuppressedIds(contract.TypeArguments[0])))
			.ToEquatableArray();

		return new TypeModel(@event, new ConsumerModel(name, inbox, events, null, location, suppressed), null);
	}

	private static void Emit(SourceProductionContext context, string assemblyName, EquatableArray<string> colliding, ImmutableArray<TypeModel> types)
	{
		var registrations = new SortedSet<string>(StringComparer.Ordinal);
		var suppressed = new List<string>();
		EventModel[] events = [.. types.Select(type => type.Event).OfType<EventModel>().OrderBy(@event => @event.Name, StringComparer.Ordinal)];

		foreach (TypeModel type in types)
		{
			if (type.Diagnostic is { } diagnostic)
			{
				context.ReportDiagnostic(diagnostic.ToDiagnostic());
			}

			if (type.Consumer is not { } consumer)
			{
				continue;
			}

			if (consumer.Open is { } open)
			{
				int closed = 0;
				foreach (EventModel @event in events.Where(@event => Satisfies(@event, open)))
				{
					_ = registrations.Add(Registration(@event.Name, open.Definition + "<" + @event.Name + ">", consumer.IsInbox && @event.IsIntegration));
					suppressed.AddRange(consumer.SuppressedIds.Items);
					suppressed.AddRange(@event.SuppressedIds.Items);
					closed++;
				}

				if (closed == 0)
				{
					context.ReportDiagnostic(Diagnostic.Create(UnmatchedOpenConsumer, consumer.Location?.ToLocation() ?? Location.None, consumer.Name));
				}

				continue;
			}

			foreach (ConsumedEvent @event in consumer.Events)
			{
				_ = registrations.Add(Registration(@event.Name, consumer.Name, consumer.IsInbox && @event.IsIntegration));
				suppressed.AddRange(consumer.SuppressedIds.Items);
				suppressed.AddRange(@event.SuppressedIds.Items);
			}
		}

		if (registrations.Count == 0)
		{
			return;
		}

		GeneratedNames.Report(context, MetadataName(assemblyName), colliding);

		string name = Identifiers.Assembly(assemblyName);
		string escaped = assemblyName.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
		string version = typeof(EventConsumerRegistrationGenerator).Assembly.GetName().Version?.ToString() ?? "0.0.0.0";

		var source = new StringBuilder();
		_ = source
			.Append("// <auto-generated/>\r\n")
			.Append("#nullable enable\r\n")
			// An [Obsolete] (warning form) or [Experimental] consumer or event: the ids its references raise.
			.Append(Usage.Pragma(suppressed, "\r\n"))
			.Append("\r\n")
			.Append("namespace System.Events.Generated\r\n")
			.Append("{\r\n")
			.Append("    /// <summary>Registers the event consumers declared in the ").Append(escaped).Append(" assembly with closed types.</summary>\r\n")
			.Append("    [global::System.CodeDom.Compiler.GeneratedCode(\"Xpandables.Generators.EventConsumerRegistrationGenerator\", \"").Append(version).Append("\")]\r\n")
			.Append("    public static class ").Append(name).Append("EventConsumerRegistrations\r\n")
			.Append("    {\r\n")
			.Append("        /// <summary>\r\n")
			.Append("        /// Registers every event consumer of the ").Append(escaped).Append(" assembly; the inbox consumers of integration events are\r\n")
			.Append("        /// wrapped in the inbox behavior.\r\n")
			.Append("        /// </summary>\r\n")
			.Append("        /// <param name=\"services\">The service collection.</param>\r\n")
			.Append("        /// <returns>The service collection for chaining.</returns>\r\n")
			.Append("        public static ").Append(ServiceCollection).Append(" AddX").Append(name).Append("EventConsumers(this ").Append(ServiceCollection).Append(" services)\r\n")
			.Append("        {\r\n")
			.Append("            global::System.ArgumentNullException.ThrowIfNull(services);\r\n");

		foreach (string registration in registrations)
		{
			_ = source.Append("            ").Append(registration).Append("\r\n");
		}

		_ = source
			.Append("            return services;\r\n")
			.Append("        }\r\n")
			.Append("    }\r\n")
			.Append("}\r\n");

		context.AddSource(name + "EventConsumerRegistrations.g.cs", source.ToString());
	}

	private static string Registration(string @event, string consumer, bool inbox) =>
		inbox
			? Extensions + ".AddXInboxEventConsumer<" + @event + ", " + consumer + ">(services);"
			: Extensions + ".AddXEventConsumer<" + @event + ", " + consumer + ">(services, null);";

	private static bool Satisfies(EventModel @event, OpenConsumer open) =>
		!open.RequiresStruct
		&& (!open.RequiresNew || @event.SatisfiesNew)
		&& open.Constraints.Items.All(constraint =>
			@event.Supertypes.Items.Contains(string.Format(CultureInfo.InvariantCulture, constraint, @event.Name), StringComparer.Ordinal));

	/// <summary>
	/// A constraint as a template, <c>{0}</c> standing for the event: <c>IEquatable&lt;TEvent&gt;</c> becomes
	/// <c>global::System.IEquatable&lt;{0}&gt;</c>, <c>IBox&lt;TEvent[]&gt;</c> <c>global::N.IBox&lt;{0}[]&gt;</c>. A
	/// constraint mentioning the event in a tuple or in a type argument of a generic container keeps the parameter's
	/// name and matches nothing (XEC002).
	/// </summary>
	private static string ConstraintTemplate(ITypeSymbol constraint, ITypeParameterSymbol parameter) =>
		constraint switch
		{
			_ when SymbolEqualityComparer.Default.Equals(constraint, parameter) => "{0}",
			IArrayTypeSymbol array when Mentions(array, parameter) =>
				ConstraintTemplate(array.ElementType, parameter) + "[" + new string(',', array.Rank - 1) + "]",
			INamedTypeSymbol { IsGenericType: true, IsTupleType: false } named
				when Mentions(named, parameter) && named.ContainingType is not { IsGenericType: true } =>
				named.ConstructedFrom.ToDisplayString(DefinitionFormat)
					+ "<" + string.Join(", ", named.TypeArguments.Select(argument => ConstraintTemplate(argument, parameter))) + ">",
			_ => constraint.ToDisplayString(NameFormat),
		};

	private static bool Mentions(ITypeSymbol type, ITypeParameterSymbol parameter) =>
		SymbolEqualityComparer.Default.Equals(type, parameter)
		|| (type is INamedTypeSymbol named && named.TypeArguments.Any(argument => Mentions(argument, parameter)))
		|| (type is IArrayTypeSymbol array && Mentions(array.ElementType, parameter));

	private static IEnumerable<string> Supertypes(INamedTypeSymbol type)
	{
		for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
		{
			yield return current.ToDisplayString(NameFormat);
		}

		foreach (INamedTypeSymbol contract in type.AllInterfaces)
		{
			yield return contract.ToDisplayString(NameFormat);
		}
	}

	private static bool Implements(ITypeSymbol type, INamedTypeSymbol contract) =>
		type.AllInterfaces.Contains(contract, SymbolEqualityComparer.Default);

	/// <summary>
	/// Whether generated code in the assembly can name <paramref name="type"/>: not private or protected, not file-local,
	/// and not nested in a file-local or generic type.
	/// </summary>
	private static bool IsAccessible(INamedTypeSymbol type)
	{
		for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
		{
			if (current.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal)
				|| current.IsFileLocal
				|| (!SymbolEqualityComparer.Default.Equals(current, type) && current.TypeParameters.Length > 0))
			{
				return false;
			}
		}

		return true;
	}

	private sealed record TypeModel(EventModel? Event, ConsumerModel? Consumer, DiagnosticInfo? Diagnostic);

	private sealed record EventModel(string Name, EquatableArray<string> Supertypes, bool SatisfiesNew, bool IsIntegration, EquatableArray<string> SuppressedIds);

	private sealed record ConsumerModel(
		string Name,
		bool IsInbox,
		EquatableArray<ConsumedEvent> Events,
		OpenConsumer? Open,
		LocationInfo? Location,
		EquatableArray<string> SuppressedIds);

	private sealed record ConsumedEvent(string Name, bool IsIntegration, EquatableArray<string> SuppressedIds);

	private sealed record OpenConsumer(string Definition, EquatableArray<string> Constraints, bool RequiresNew, bool RequiresStruct);
}
