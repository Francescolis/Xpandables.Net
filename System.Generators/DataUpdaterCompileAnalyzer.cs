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
/// Reports, inside the factory of a <c>System.Data.DataUpdater.Compile</c> call, a <c>SetProperty</c> whose constant value
/// reads the factory's argument placeholder (XDQ005), directly or through a local the factory assigned from it. The
/// constant overload evaluates its value when the factory runs, once: the compiled update would then write the
/// placeholder — <c>default</c>, or a paging marker for an <c>int</c> — on every execution instead of the bound argument.
/// The computed overload, <c>SetProperty(e =&gt; e.X, e =&gt; args.Value)</c>, emits a parameter. The analysis stays
/// inside the factory lambda: an updater built by a method the factory calls is not followed. Nothing is analyzed in a
/// compilation that does not reference Xpandables.Data.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DataUpdaterCompileAnalyzer : DiagnosticAnalyzer
{
	private const string UpdaterMetadataName = "System.Data.DataUpdater";
	private const string GenericUpdaterMetadataName = "System.Data.DataUpdater`1";
	private const string ExpressionMetadataName = "System.Linq.Expressions.Expression`1";

	private static readonly DiagnosticDescriptor _slotReadNow = new(
		"XDQ005",
		"A compiled update writes a placeholder",
		"SetProperty evaluates '{0}' once, when the update is compiled, and it reads the factory's argument '{1}': every execution would write the placeholder instead of the bound argument. Read the argument inside a computed value: SetProperty(e => …, e => …).",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true,
		description: "Inside DataUpdater.Compile, the constant overload of SetProperty evaluates its value once, when the factory runs; only an argument read inside an expression is emitted as a parameter.");

	/// <inheritdoc/>
	public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [_slotReadNow];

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
			INamedTypeSymbol? updater = start.Compilation.GetTypeByMetadataName(UpdaterMetadataName);
			INamedTypeSymbol? genericUpdater = start.Compilation.GetTypeByMetadataName(GenericUpdaterMetadataName);
			INamedTypeSymbol? expression = start.Compilation.GetTypeByMetadataName(ExpressionMetadataName);
			if (updater is null || genericUpdater is null || expression is null)
			{
				return;
			}

			start.RegisterOperationAction(
				operation => Analyze(operation, updater, genericUpdater, expression),
				OperationKind.Invocation);
		});
	}

	private static void Analyze(
		OperationAnalysisContext context, INamedTypeSymbol updater, INamedTypeSymbol genericUpdater, INamedTypeSymbol expression)
	{
		// SetProperty(property, TProperty value), on an updater or the static DataUpdater.SetProperty that starts one: the
		// overload whose value is not an expression tree.
		if (context.Operation is not IInvocationOperation { TargetMethod.Name: "SetProperty", Arguments.Length: 2 } invocation
			|| invocation.TargetMethod.ContainingType?.OriginalDefinition is not { } declaring
			|| !(SymbolEqualityComparer.Default.Equals(declaring, genericUpdater) || SymbolEqualityComparer.Default.Equals(declaring, updater))
			|| invocation.TargetMethod.OriginalDefinition.Parameters[1].Type is INamedTypeSymbol { OriginalDefinition: var valueType }
				&& SymbolEqualityComparer.Default.Equals(valueType, expression)
			|| CompileFactory(invocation, updater) is not { } factory)
		{
			return;
		}

		ImmutableArray<IParameterSymbol> placeholders = factory.Symbol.Parameters;
		if (placeholders.IsEmpty)
		{
			return;
		}

		Dictionary<ILocalSymbol, string> fromPlaceholders = LocalsReadingThePlaceholders(factory, placeholders);
		IArgumentOperation value = invocation.Arguments.First(argument => argument.Parameter?.Ordinal == 1);
		if (FirstRead(value.Value, placeholders, fromPlaceholders) is { } read)
		{
			context.ReportDiagnostic(Diagnostic.Create(_slotReadNow, value.Syntax.GetLocation(), value.Syntax.ToString(), read));
		}
	}

	// The factory lambda the invocation runs in, when that lambda is the argument of DataUpdater.Compile.
	private static IAnonymousFunctionOperation? CompileFactory(IOperation operation, INamedTypeSymbol updater)
	{
		for (IOperation? current = operation.Parent; current is not null; current = current.Parent)
		{
			if (current is not IAnonymousFunctionOperation lambda)
			{
				continue;
			}

			IOperation? parent = lambda.Parent;
			while (parent is IDelegateCreationOperation or IConversionOperation)
			{
				parent = parent.Parent;
			}

			if (parent is IArgumentOperation { Parent: IInvocationOperation compile }
				&& compile.TargetMethod.Name == "Compile"
				&& SymbolEqualityComparer.Default.Equals(compile.TargetMethod.ContainingType, updater))
			{
				return lambda;
			}
		}

		return null;
	}

	// The locals of the factory whose value comes from a placeholder (var v = args.Value; v = v * 2;), each with the read
	// it comes from: until no assignment adds one.
	private static Dictionary<ILocalSymbol, string> LocalsReadingThePlaceholders(
		IAnonymousFunctionOperation factory, ImmutableArray<IParameterSymbol> placeholders)
	{
		var locals = new Dictionary<ILocalSymbol, string>(SymbolEqualityComparer.Default);
		bool added = true;
		while (added)
		{
			added = false;
			foreach (IOperation operation in factory.Body.Descendants())
			{
				(ILocalSymbol? local, IOperation? assigned) = operation switch
				{
					IVariableDeclaratorOperation { Initializer.Value: var initializer } declarator => (declarator.Symbol, initializer),
					ISimpleAssignmentOperation { Target: ILocalReferenceOperation target } assignment => (target.Local, assignment.Value),
					_ => (null, null),
				};

				if (local is not null && assigned is not null && !locals.ContainsKey(local)
					&& FirstRead(assigned, placeholders, locals) is { } read)
				{
					locals[local] = read;
					added = true;
				}
			}
		}

		return locals;
	}

	// The first read of a placeholder in a value evaluated now — directly, or through a local holding one — as written.
	private static string? FirstRead(
		IOperation value, ImmutableArray<IParameterSymbol> placeholders, Dictionary<ILocalSymbol, string> locals)
	{
		foreach (IOperation operation in value.DescendantsAndSelf())
		{
			if (IsInsideNameOf(operation, value))
			{
				continue;
			}

			if (operation is IParameterReferenceOperation reference
				&& placeholders.Contains(reference.Parameter, SymbolEqualityComparer.Default))
			{
				return operation.Parent is IPropertyReferenceOperation property ? property.Syntax.ToString() : reference.Syntax.ToString();
			}

			if (operation is ILocalReferenceOperation local && locals.TryGetValue(local.Local, out string? read))
			{
				return read;
			}
		}

		return null;
	}

	// Whether the operation is the argument of a nameof, up to and including the root of the value.
	private static bool IsInsideNameOf(IOperation operation, IOperation root)
	{
		for (IOperation? current = operation; current is not null; current = current.Parent)
		{
			if (current is INameOfOperation)
			{
				return true;
			}

			if (current == root)
			{
				break;
			}
		}

		return false;
	}
}
