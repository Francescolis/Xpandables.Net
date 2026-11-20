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
using System.Security;
using System.Text;

using Microsoft.CodeAnalysis;

namespace System.Sagas;

/// <summary>
/// Generates, for an assembly that declares sagas, one registration method
/// <c>System.Sagas.Generated.{Assembly}SagaRegistrations.AddX{Assembly}Sagas(IServiceCollection)</c> that registers every
/// saga with <c>AddXSaga&lt;TSaga&gt;()</c>: closed at compile time, so that the registration works under Native AOT.
/// </summary>
/// <remarks>Each accessible, non-abstract, non-generic class deriving from <c>System.Sagas.Saga&lt;TData&gt;</c> with a
/// public parameterless constructor is registered; <c>[ExcludeFromRegistration]</c> leaves one out (a previous version
/// registered by hand, a test saga). Nothing is generated without Xpandables.Sagas, nor in the assembly that declares it.</remarks>
[Generator]
public sealed class SagaRegistrationGenerator : IIncrementalGenerator
{
	/// <summary>The tracking name of the step that turns one type declaration into its model.</summary>
	internal const string TypesStep = "SagaTypes";

	private const string SagaMetadataName = "System.Sagas.Saga`1";
	private const string Extensions = "global::Microsoft.Extensions.DependencyInjection.ISagaExtensions";
	private const string ServiceCollection = "global::Microsoft.Extensions.DependencyInjection.IServiceCollection";

	private static readonly DiagnosticDescriptor UnregisteredSaga = new(
		"XSG001",
		"Saga cannot be registered by generated code",
		"'{0}' is not registered by AddX{1}Sagas(): {2}",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	/// <inheritdoc/>
	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<SagaModel> sagas = context.SyntaxProvider
			.CreateSyntaxProvider(
				static (node, _) => Pipeline.IsClassWithBaseList(node),
				static (syntax, cancellationToken) => Parse(syntax, cancellationToken))
			.WhereNotNull()
			.WithTrackingName(TypesStep);

		IncrementalValueProvider<(string Name, EquatableArray<string> Colliding)> assembly = context.CompilationProvider
			.Select(static (compilation, cancellationToken) =>
			{
				string name = Pipeline.AssemblyName(compilation);
				return (name, GeneratedNames.Colliding(compilation, MetadataName(name), cancellationToken));
			});

		context.RegisterSourceOutput(
			sagas.Collect().Combine(assembly),
			static (sourceContext, input) => Emit(sourceContext, input.Right.Name, input.Right.Colliding, input.Left));
	}

	private static string MetadataName(string assemblyName) =>
		"System.Sagas.Generated." + Identifiers.Assembly(assemblyName) + "SagaRegistrations";

	private static SagaModel? Parse(GeneratorSyntaxContext context, CancellationToken cancellationToken)
	{
		Compilation compilation = context.SemanticModel.Compilation;
		if (compilation.GetTypeByMetadataName(SagaMetadataName) is not { } sagaBase
			|| SymbolEqualityComparer.Default.Equals(sagaBase.ContainingAssembly, compilation.Assembly))
		{
			return null;
		}

		if (context.SemanticModel.GetDeclaredSymbol(context.Node, cancellationToken) is not INamedTypeSymbol { TypeKind: TypeKind.Class, IsAbstract: false, IsStatic: false } type
			|| Usage.IsExcludedFromRegistration(type)
			|| !Pipeline.IsFirstCandidate(type, context.Node, Pipeline.IsClassWithBaseList, cancellationToken))
		{
			return null;
		}

		bool isSaga = false;
		for (INamedTypeSymbol? current = type.BaseType; current is not null; current = current.BaseType)
		{
			if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, sagaBase))
			{
				isSaga = true;
				break;
			}
		}

		if (!isSaga)
		{
			return null;
		}

		string name = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
		string? reason =
			type.IsGenericType || (type.ContainingType?.IsGenericType ?? false) ? "a generic saga cannot be closed by generated code; register it by hand"
			: !Reachability.IsReachable(type, compilation) ? "make it internal or public"
			: Usage.IsErrorObsolete(type) ? "it is [Obsolete] as an error, which generated code cannot reference"
			: !type.InstanceConstructors.Any(constructor => constructor.Parameters.Length == 0 && constructor.DeclaredAccessibility is Accessibility.Public)
				? "AddXSaga<TSaga>() needs a public parameterless constructor"
			: null;

		return new SagaModel(name, reason is null ? null : new SagaProblem(reason, LocationInfo.From(type.Locations.FirstOrDefault())), Usage.SuppressedIds(type));
	}

	private static void Emit(SourceProductionContext context, string assemblyName, EquatableArray<string> colliding, ImmutableArray<SagaModel> sagas)
	{
		string name = Identifiers.Assembly(assemblyName);
		var registered = new List<string>();
		var suppressed = new List<string>();
		foreach (SagaModel saga in sagas.OrderBy(saga => saga.Name, StringComparer.Ordinal))
		{
			if (saga.Problem is { } problem)
			{
				context.ReportDiagnostic(Diagnostic.Create(UnregisteredSaga, problem.Location?.ToLocation() ?? Location.None, saga.Name, name, problem.Reason));
				continue;
			}

			registered.Add(saga.Name);
			suppressed.AddRange(saga.SuppressedIds.Items);
		}

		if (registered.Count == 0)
		{
			return;
		}

		GeneratedNames.Report(context, MetadataName(assemblyName), colliding);
		string escaped = SecurityElement.Escape(assemblyName);

		var source = new StringBuilder();
		_ = source
			.Append(GeneratedText.Header(suppressed))
			.Append("\r\n")
			.Append("namespace System.Sagas.Generated\r\n")
			.Append("{\r\n")
			.Append("    /// <summary>Registers the sagas declared in the ").Append(escaped).Append(" assembly.</summary>\r\n")
			.Append("    ").Append(GeneratedText.GeneratedCodeAttribute).Append("\r\n")
			.Append("    public static class ").Append(name).Append("SagaRegistrations\r\n")
			.Append("    {\r\n")
			.Append("        /// <summary>Registers every saga of the ").Append(escaped).Append(" assembly with <c>AddXSaga&lt;TSaga&gt;()</c>; call <c>AddXSagas()</c> too.</summary>\r\n")
			.Append("        /// <param name=\"services\">The service collection.</param>\r\n")
			.Append("        /// <returns>The service collection for chaining.</returns>\r\n")
			.Append("        public static ").Append(ServiceCollection).Append(" AddX").Append(name).Append("Sagas(this ").Append(ServiceCollection).Append(" services)\r\n")
			.Append("        {\r\n")
			.Append("            global::System.ArgumentNullException.ThrowIfNull(services);\r\n");
		foreach (string saga in registered)
		{
			_ = source.Append("            ").Append(Extensions).Append(".AddXSaga<").Append(saga).Append(">(services);\r\n");
		}

		_ = source
			.Append("            return services;\r\n")
			.Append("        }\r\n")
			.Append("    }\r\n")
			.Append("}\r\n");

		context.AddSource(name + "SagaRegistrations.g.cs", source.ToString());
	}

	private sealed record SagaModel(string Name, SagaProblem? Problem, EquatableArray<string> SuppressedIds);

	private sealed record SagaProblem(string Reason, LocationInfo? Location);
}
