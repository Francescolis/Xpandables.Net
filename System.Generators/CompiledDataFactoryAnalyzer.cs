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
using System.Collections.Generic;
using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace System.Data;

/// <summary>
/// Analyzes the factory of a <c>System.Data.DataQuery.Compile</c> or <c>System.Data.DataUpdater.Compile</c> call. The
/// factory runs once, and only an argument read directly inside an expression tree (<c>e =&gt; e.X == args.Value</c>)
/// becomes a parameter; every other value is evaluated then and kept in the compiled statement.
/// <list type="bullet">
/// <item>XDQ005 (error): an argument read evaluated by the factory — a constant <c>SetProperty</c> value, an argument of
/// a method the factory calls, a condition, a local captured by an expression — holds the placeholder (<c>default</c>,
/// or a paging marker for an <c>int</c>) instead of the bound argument. Passing it to <c>Skip</c>, <c>Take</c>,
/// <c>Top</c> or <c>Page</c>, directly or through a local, is how an <c>int</c> argument pages, and is not reported;
/// nor is passing the argument object itself, whose properties stay arguments wherever an expression reads them.</item>
/// <item>XDQ006 (warning): a value that changes between calls — <c>DateTime.UtcNow</c>, <c>Guid.NewGuid()</c>,
/// <c>TimeProvider.GetUtcNow()</c>, … — read in the factory is fixed for every execution.</item>
/// </list>
/// Nothing is analyzed in a compilation that does not reference Xpandables.Data.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CompiledDataFactoryAnalyzer : DiagnosticAnalyzer
{
	private static readonly DiagnosticDescriptor _placeholderEvaluated = new(
		"XDQ005",
		"A compiled statement holds a placeholder",
		"'{0}'{1} is evaluated once, when the factory runs: every execution would use the placeholder instead of the bound argument. Read the argument directly inside an expression: Where(e => e.X == {2}), SetProperty(e => e.X, e => {2}).",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true,
		description: "The factory of DataQuery.Compile and DataUpdater.Compile runs once; only an argument read directly inside an expression tree is emitted as a parameter, and an int argument passed to Skip, Take, Top or Page pages.");

	private static readonly DiagnosticDescriptor _valueFixed = new(
		"XDQ006",
		"A compiled statement fixes a changing value",
		"'{0}' is read once, when the compiled statement is produced: every execution would use that same value. Pass it as an argument of the compiled query or update.",
		"Usage",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true,
		description: "The factory of DataQuery.Compile and DataUpdater.Compile runs once, and every value it reads that is not an argument is kept in the compiled statement, even inside an expression tree.");

	// Members whose value changes between calls, by containing type.
	private static readonly (string Type, string[] Members)[] _changingMembers =
	[
		("System.DateTime", ["Now", "UtcNow", "Today"]),
		("System.DateTimeOffset", ["Now", "UtcNow"]),
		("System.Guid", ["NewGuid", "CreateVersion7"]),
		("System.TimeProvider", ["GetUtcNow", "GetLocalNow", "GetTimestamp"]),
		("System.Environment", ["TickCount", "TickCount64"]),
		("System.Diagnostics.Stopwatch", ["GetTimestamp"]),
		("System.Random", ["Next", "NextDouble", "NextInt64", "NextSingle"]),
	];

	private static readonly string[] _pagingMethods = ["Skip", "Take", "Top", "Page"];

	/// <inheritdoc/>
	public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [_placeholderEvaluated, _valueFixed];

	/// <inheritdoc/>
	public override void Initialize(AnalysisContext context)
	{
		if (context is null)
		{
			throw new ArgumentNullException(nameof(context));
		}

		context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
		context.EnableConcurrentExecution();
		context.RegisterCompilationStartAction(static start =>
		{
			Compilation compilation = start.Compilation;
			INamedTypeSymbol? query = compilation.GetTypeByMetadataName("System.Data.DataQuery");
			INamedTypeSymbol? updater = compilation.GetTypeByMetadataName("System.Data.DataUpdater");
			INamedTypeSymbol? expression = compilation.GetTypeByMetadataName("System.Linq.Expressions.Expression`1");
			if ((query is null && updater is null) || expression is null)
			{
				return;
			}

			var changing = new Dictionary<INamedTypeSymbol, string[]>(SymbolEqualityComparer.Default);
			foreach ((string type, string[] members) in _changingMembers)
			{
				if (compilation.GetTypeByMetadataName(type) is { } symbol)
				{
					changing[symbol] = members;
				}
			}

			var known = new Known(query, updater, compilation.GetTypeByMetadataName("System.Data.DataQueryBuilder`1"), expression, changing);
			start.RegisterOperationAction(operation => Analyze(operation, known), OperationKind.Invocation);
		});
	}

	private sealed record Known(
		INamedTypeSymbol? Query,
		INamedTypeSymbol? Updater,
		INamedTypeSymbol? Builder,
		INamedTypeSymbol Expression,
		Dictionary<INamedTypeSymbol, string[]> Changing);

	private static void Analyze(OperationAnalysisContext context, Known known)
	{
		if (context.Operation is not IInvocationOperation { TargetMethod.Name: "Compile" } compile
			|| !(SymbolEqualityComparer.Default.Equals(compile.TargetMethod.ContainingType, known.Query)
				|| SymbolEqualityComparer.Default.Equals(compile.TargetMethod.ContainingType, known.Updater)))
		{
			return;
		}

		foreach (IArgumentOperation argument in compile.Arguments)
		{
			IOperation value = argument.Value;
			while (value is IDelegateCreationOperation or IConversionOperation)
			{
				value = value is IDelegateCreationOperation creation ? creation.Target : ((IConversionOperation)value).Operand;
			}

			if (value is IAnonymousFunctionOperation factory)
			{
				AnalyzeFactory(context, factory, known);
			}
		}
	}

	private static void AnalyzeFactory(OperationAnalysisContext context, IAnonymousFunctionOperation factory, Known known)
	{
		foreach (IOperation operation in factory.Body.Descendants())
		{
			if (ChangingMember(operation, known) is not null && !IsInsideNameOf(operation, factory))
			{
				context.ReportDiagnostic(Diagnostic.Create(_valueFixed, operation.Syntax.GetLocation(), operation.Syntax.ToString()));
			}
		}

		ImmutableArray<IParameterSymbol> placeholders = factory.Symbol.Parameters;
		if (placeholders.IsEmpty)
		{
			return;
		}

		// The locals holding a placeholder (var v = args.Value; v = v * 2;), each with the read it comes from: until no
		// assignment adds one. Then every read evaluated now that does not page and does not feed one of these locals.
		var locals = new Dictionary<ILocalSymbol, string>(SymbolEqualityComparer.Default);
		var reads = new List<(IOperation Read, string Origin, Sink Sink)>();
		bool added = true;
		while (added)
		{
			added = false;
			reads.Clear();
			foreach (IOperation operation in factory.Body.Descendants())
			{
				if (Origin(operation, factory, placeholders, locals, known) is not { } origin)
				{
					continue;
				}

				Sink sink = SinkOf(operation, factory, known);
				reads.Add((operation, origin, sink));
				if (sink.Local is { } local && !locals.ContainsKey(local))
				{
					locals[local] = origin;
					added = true;
				}
			}
		}

		foreach ((IOperation _, string origin, Sink sink) in reads)
		{
			if (sink.Reported is { } value)
			{
				string text = value.Syntax.ToString();
				string from = text == origin ? "" : $", which reads the argument '{origin}',";
				context.ReportDiagnostic(Diagnostic.Create(_placeholderEvaluated, value.Syntax.GetLocation(), text, from, origin));
			}
		}
	}

	// Where an evaluated read ends: a local it is stored in, the value to report, or neither (it pages, or is a nameof).
	private readonly record struct Sink(ILocalSymbol? Local, IOperation? Reported);

	// The argument read, as written, when the operation reads a placeholder that is evaluated now: a property of the
	// argument outside an expression tree, or a local holding a placeholder anywhere — an expression tree captures it.
	private static string? Origin(
		IOperation operation, IAnonymousFunctionOperation factory, ImmutableArray<IParameterSymbol> placeholders,
		Dictionary<ILocalSymbol, string> locals, Known known)
	{
		switch (operation)
		{
			case IPropertyReferenceOperation { Instance: IParameterReferenceOperation parameter }
				when placeholders.Contains(parameter.Parameter, SymbolEqualityComparer.Default)
					&& !IsInsideExpressionTree(operation, factory, known.Expression):
				return operation.Syntax.ToString();
			case ILocalReferenceOperation local
				when locals.TryGetValue(local.Local, out string? origin)
					&& !(operation.Parent is IAssignmentOperation assignment && assignment.Target == operation):
				return origin;
			default:
				return null;
		}
	}

	private static Sink SinkOf(IOperation read, IAnonymousFunctionOperation factory, Known known)
	{
		// A local read inside an expression tree is a captured value: the tree holds what the local held.
		if (read is ILocalReferenceOperation && IsInsideExpressionTree(read, factory, known.Expression))
		{
			return new Sink(null, read);
		}

		IOperation value = read;
		for (IOperation? parent = read.Parent; parent is not null && parent != factory; value = parent, parent = parent.Parent)
		{
			switch (parent)
			{
				case INameOfOperation:
					return default;
				case IArgumentOperation argument:
					return argument.Parent is IInvocationOperation invocation && IsPaging(invocation, known)
						? default
						: new Sink(null, argument.Value);
				case IVariableInitializerOperation { Parent: IVariableDeclaratorOperation declarator }:
					return new Sink(declarator.Symbol, null);
				case ISimpleAssignmentOperation { Target: ILocalReferenceOperation target } assignment when assignment.Value == value:
					return new Sink(target.Local, null);
				case IAssignmentOperation or IAnonymousFunctionOperation:
					return new Sink(null, value);
				case { Type: null }:
					// A statement — a return, an if, an expression statement — uses the value as it is now.
					return new Sink(null, value);
			}
		}

		return new Sink(null, value);
	}

	private static bool IsPaging(IInvocationOperation invocation, Known known) =>
		known.Builder is not null
		&& SymbolEqualityComparer.Default.Equals(invocation.TargetMethod.ContainingType?.OriginalDefinition, known.Builder)
		&& Array.IndexOf(_pagingMethods, invocation.TargetMethod.Name) >= 0;

	// Whether a lambda between the operation and the factory is converted to an expression tree.
	private static bool IsInsideExpressionTree(IOperation operation, IAnonymousFunctionOperation factory, INamedTypeSymbol expression)
	{
		for (IOperation? current = operation.Parent; current is not null && current != factory; current = current.Parent)
		{
			if (current is IAnonymousFunctionOperation lambda
				&& lambda.SemanticModel?.GetTypeInfo(lambda.Syntax).ConvertedType is INamedTypeSymbol { OriginalDefinition: var converted }
				&& SymbolEqualityComparer.Default.Equals(converted, expression))
			{
				return true;
			}
		}

		return false;
	}

	// The member whose value changes between calls that the operation reads, if any: overrides included.
	private static ISymbol? ChangingMember(IOperation operation, Known known)
	{
		ISymbol? member = operation switch
		{
			IPropertyReferenceOperation property => property.Property,
			IInvocationOperation invocation => invocation.TargetMethod,
			_ => null,
		};

		for (ISymbol? current = member; current is not null; current = current switch
		{
			IMethodSymbol method => method.OverriddenMethod,
			IPropertySymbol property => property.OverriddenProperty,
			_ => null,
		})
		{
			if (current.ContainingType?.OriginalDefinition is { } type
				&& known.Changing.TryGetValue(type, out string[]? names)
				&& Array.IndexOf(names, current.Name) >= 0)
			{
				return current;
			}
		}

		return null;
	}

	// Whether the operation is the argument of a nameof, up to the factory.
	private static bool IsInsideNameOf(IOperation operation, IOperation factory)
	{
		for (IOperation? current = operation; current is not null && current != factory; current = current.Parent)
		{
			if (current is INameOfOperation)
			{
				return true;
			}
		}

		return false;
	}
}
