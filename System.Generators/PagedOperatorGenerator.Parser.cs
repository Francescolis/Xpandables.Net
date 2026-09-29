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

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace System.Linq;

public sealed partial class PagedOperatorGenerator
{
	private enum OperatorShape
	{
		Wrap,
		WrapOrdered,
		NotGeneratable,
	}

	/// <summary>An immutable array compared by content, so that the model records compare by value.</summary>
	private readonly struct EquatableArray<T>(ImmutableArray<T> items) : IEquatable<EquatableArray<T>>
		where T : IEquatable<T>
	{
		private readonly ImmutableArray<T> _items = items.IsDefault ? [] : items;

		/// <summary>
		/// Never default, even for <c>default(EquatableArray&lt;T&gt;)</c>: a primary-constructor field
		/// initializer does not run when the struct itself is default-initialized, so the getter re-checks.
		/// </summary>
		public ImmutableArray<T> Items => _items.IsDefault ? [] : _items;

		public static bool operator ==(EquatableArray<T> left, EquatableArray<T> right) => left.Equals(right);

		public static bool operator !=(EquatableArray<T> left, EquatableArray<T> right) => !left.Equals(right);

		public bool Equals(EquatableArray<T> other) => Items.SequenceEqual(other.Items);

		public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

		public override int GetHashCode()
		{
			int hash = 17;
			foreach (T item in Items)
			{
				hash = unchecked((hash * 31) + (item?.GetHashCode() ?? 0));
			}

			return hash;
		}
	}

	private sealed record ParameterSpec(string Name, string Type, string? DefaultValue, bool IsParams);

	/// <summary>One BCL overload without a hand-written paged counterpart: everything the emitter writes.</summary>
	private sealed record OperatorSpec(
		string Name,
		string Key,
		EquatableArray<string> TypeParams,
		EquatableArray<string> Constraints,
		string ReturnType,
		string ReceiverName,
		string ReceiverType,
		EquatableArray<ParameterSpec> Params,
		string Cref,
		OperatorShape Shape,
		string? Reason,
		string TargetClass);

	private sealed record LocationSpec(
		string Path,
		int Start,
		int Length,
		int StartLine,
		int StartCharacter,
		int EndLine,
		int EndCharacter)
	{
		public static LocationSpec? From(Location? location)
		{
			if (location is null || !location.IsInSource)
			{
				return null;
			}

			FileLinePositionSpan span = location.GetLineSpan();
			return new LocationSpec(
				span.Path,
				location.SourceSpan.Start,
				location.SourceSpan.Length,
				span.StartLinePosition.Line,
				span.StartLinePosition.Character,
				span.EndLinePosition.Line,
				span.EndLinePosition.Character);
		}

		public Location ToLocation() =>
			Location.Create(
				Path,
				new TextSpan(Start, Length),
				new LinePositionSpan(new LinePosition(StartLine, StartCharacter), new LinePosition(EndLine, EndCharacter)));
	}

	private sealed record DiagnosticSpec(string Id, EquatableArray<string> Arguments, LocationSpec? Location);

	private sealed record GenerationPlan(EquatableArray<OperatorSpec> Operators, EquatableArray<DiagnosticSpec> Diagnostics)
	{
		/// <summary>The plan of a compilation that owns no paged operator: nothing to emit, nothing to report.</summary>
		public static GenerationPlan Empty { get; } = new(new([]), new([]));
	}

	private static class Parser
	{
		internal const string FallbackClass = "PagedOperatorExtensions";

		private const string AsyncEnumerableName = "System.Linq.AsyncEnumerable";
		private const string SequenceName = "System.Collections.Generic.IAsyncEnumerable`1";
		private const string OrderedSequenceName = "System.Linq.IOrderedAsyncEnumerable`1";
		private const string PagedName = "System.Collections.Generic.IAsyncPagedEnumerable`1";
		private const string OrderedPagedName = "System.Collections.Generic.IOrderedAsyncPagedEnumerable`1";
		private const string OwnerAttributeName = "System.Linq.OwnsPagedOperatorsAttribute";

		private static readonly SymbolDisplayFormat _typeFormat =
			SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

		private static readonly SymbolDisplayFormat _messageFormat = new(
			genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
			memberOptions: SymbolDisplayMemberOptions.IncludeParameters,
			parameterOptions: SymbolDisplayParameterOptions.IncludeType,
			miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

		// Attributes the compiler writes for nullability and tuple names; any other parameter attribute may carry
		// meaning a forwarding overload would drop.
		private static readonly ImmutableHashSet<string> _neutralAttributes = ImmutableHashSet.Create(
			StringComparer.Ordinal,
			"System.Runtime.CompilerServices.NullableAttribute",
			"System.Runtime.CompilerServices.NullableContextAttribute",
			"System.Runtime.CompilerServices.TupleElementNamesAttribute");

		internal static GenerationPlan Parse(Compilation compilation, CancellationToken cancellationToken)
		{
			var diagnostics = new List<DiagnosticSpec>();

			INamedTypeSymbol? bcl = Resolve(compilation, AsyncEnumerableName, diagnostics);
			INamedTypeSymbol? sequence = Resolve(compilation, SequenceName, diagnostics);
			INamedTypeSymbol? orderedSequence = Resolve(compilation, OrderedSequenceName, diagnostics);
			INamedTypeSymbol? paged = Resolve(compilation, PagedName, diagnostics);
			INamedTypeSymbol? orderedPaged = Resolve(compilation, OrderedPagedName, diagnostics);
			INamedTypeSymbol? ownerAttribute = Resolve(compilation, OwnerAttributeName, diagnostics);

			if (bcl is null || sequence is null || orderedSequence is null || paged is null || orderedPaged is null || ownerAttribute is null)
			{
				return new GenerationPlan(new([]), new([.. diagnostics]));
			}

			INamedTypeSymbol[] types = [.. AllTypes(compilation.Assembly.GlobalNamespace)
				.OrderBy(static t => t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), StringComparer.Ordinal)];

			Dictionary<string, (string Class, LocationSpec? Location)> owners = ReadOwners(types, ownerAttribute, diagnostics, cancellationToken);
			HashSet<string> declared = ReadDeclared(types, paged, orderedPaged);

			var operators = new List<OperatorSpec>();
			foreach (IMethodSymbol method in bcl.GetMembers().OfType<IMethodSymbol>())
			{
				cancellationToken.ThrowIfCancellationRequested();

				if (!IsOperator(method, sequence, orderedSequence))
				{
					continue;
				}

				bool orderedReceiver = SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type.OriginalDefinition, orderedSequence);
				string key = Key(method, orderedReceiver);
				if (declared.Contains(key))
				{
					continue; // Hand-written wins.
				}

				(string targetClass, LocationSpec? ownerLocation) = owners.TryGetValue(method.Name, out (string Class, LocationSpec? Location) owner)
					? owner
					: (FallbackClass, null);

				OperatorSpec spec = Describe(method, key, orderedReceiver, orderedSequence, targetClass);
				if (spec.Shape == OperatorShape.NotGeneratable)
				{
					string display = method.ToDisplayString(_messageFormat);
					diagnostics.Add(new DiagnosticSpec(
						"XPG001",
						new([method.Name, display.Substring(method.Name.Length), spec.Reason ?? string.Empty]),
						ownerLocation));
				}

				operators.Add(spec);
			}

			return new GenerationPlan(
				new([.. operators.OrderBy(static o => o.Name, StringComparer.Ordinal).ThenBy(static o => o.Key, StringComparer.Ordinal)]),
				new([.. diagnostics]));
		}

		private static INamedTypeSymbol? Resolve(Compilation compilation, string metadataName, List<DiagnosticSpec> diagnostics)
		{
			INamedTypeSymbol? type = compilation.GetTypeByMetadataName(metadataName);
			if (type is null)
			{
				diagnostics.Add(new DiagnosticSpec("XPG003", new([metadataName]), null));
			}

			return type;
		}

		private static IEnumerable<INamedTypeSymbol> AllTypes(INamespaceSymbol ns)
		{
			foreach (INamedTypeSymbol type in ns.GetTypeMembers())
			{
				yield return type;
			}

			foreach (INamespaceSymbol child in ns.GetNamespaceMembers())
			{
				foreach (INamedTypeSymbol type in AllTypes(child))
				{
					yield return type;
				}
			}
		}

		private static Dictionary<string, (string Class, LocationSpec? Location)> ReadOwners(
			INamedTypeSymbol[] types,
			INamedTypeSymbol ownerAttribute,
			List<DiagnosticSpec> diagnostics,
			CancellationToken cancellationToken)
		{
			var owners = new Dictionary<string, (string Class, LocationSpec? Location)>(StringComparer.Ordinal);

			foreach (INamedTypeSymbol type in types)
			{
				foreach (AttributeData attribute in type.GetAttributes())
				{
					if (!SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, ownerAttribute))
					{
						continue;
					}

					LocationSpec? location = LocationSpec.From(attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken).GetLocation());
					string[] names = attribute.ConstructorArguments.Length == 1 && attribute.ConstructorArguments[0].Kind == TypedConstantKind.Array
						? [.. attribute.ConstructorArguments[0].Values.Select(static v => v.Value as string).OfType<string>()]
						: [];

					if (!IsPartial(type, cancellationToken))
					{
						diagnostics.Add(new DiagnosticSpec("XPG002", new([string.Join(", ", names), type.Name]), location));
					}

					foreach (string name in names)
					{
						if (owners.TryGetValue(name, out (string Class, LocationSpec? Location) existing))
						{
							diagnostics.Add(new DiagnosticSpec("XPG004", new([name, existing.Class, type.Name]), location));
						}
						else
						{
							owners[name] = (type.Name, location);
						}
					}
				}
			}

			return owners;
		}

		private static bool IsPartial(INamedTypeSymbol type, CancellationToken cancellationToken) =>
			type.DeclaringSyntaxReferences.Any(reference =>
				reference.GetSyntax(cancellationToken) is TypeDeclarationSyntax declaration
				&& declaration.Modifiers.Any(SyntaxKind.PartialKeyword));

		private static HashSet<string> ReadDeclared(INamedTypeSymbol[] types, INamedTypeSymbol paged, INamedTypeSymbol orderedPaged)
		{
			var declared = new HashSet<string>(StringComparer.Ordinal);

			foreach (INamedTypeSymbol type in types.Where(static t => t.IsStatic && t.DeclaredAccessibility == Accessibility.Public))
			{
				foreach (IMethodSymbol method in type.GetMembers().OfType<IMethodSymbol>())
				{
					if (!method.IsExtensionMethod || method.DeclaredAccessibility != Accessibility.Public)
					{
						continue;
					}

					ITypeSymbol receiver = method.Parameters[0].Type.OriginalDefinition;
					if (SymbolEqualityComparer.Default.Equals(receiver, paged))
					{
						declared.Add(Key(method, orderedReceiver: false));
					}
					else if (SymbolEqualityComparer.Default.Equals(receiver, orderedPaged))
					{
						declared.Add(Key(method, orderedReceiver: true));
					}
				}
			}

			return declared;
		}

		private static bool IsOperator(IMethodSymbol method, INamedTypeSymbol sequence, INamedTypeSymbol orderedSequence)
		{
			bool IsSequence(ITypeSymbol type) =>
				type is INamedTypeSymbol named
				&& (SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, sequence)
					|| SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, orderedSequence));

			return method.DeclaredAccessibility == Accessibility.Public
				&& method.IsStatic
				&& method.Parameters.Length > 0
				&& IsSequence(method.Parameters[0].Type)
				&& IsSequence(method.ReturnType);
		}

		/// <summary>
		/// The CLR-signature identity of an overload: name, arity, receiver kind and element type, then the ref kind
		/// and type of every later parameter, with method type parameters written <c>!!ordinal</c>. Parameter
		/// names and nullable annotations are not part of it; two methods with one key cannot coexist.
		/// </summary>
		private static string Key(IMethodSymbol method, bool orderedReceiver)
		{
			ITypeSymbol element = ((INamedTypeSymbol)method.Parameters[0].Type).TypeArguments[0];
			IEnumerable<string> tail = method.Parameters.Skip(1).Select(static p => (p.RefKind == RefKind.None ? string.Empty : p.RefKind + " ") + Normalize(p.Type));

			return method.Name + "`" + method.TypeParameters.Length
				+ "(" + (orderedReceiver ? "O<" : "P<") + Normalize(element) + ">"
				+ string.Concat(tail.Select(static t => "|" + t)) + ")";
		}

		private static string Normalize(ITypeSymbol type) => type switch
		{
			ITypeParameterSymbol parameter => (parameter.TypeParameterKind == TypeParameterKind.Method ? "!!" : "!") + parameter.Ordinal,
			IArrayTypeSymbol array => Normalize(array.ElementType) + "[" + new string(',', array.Rank - 1) + "]",
			IPointerTypeSymbol pointer => Normalize(pointer.PointedAtType) + "*",
			INamedTypeSymbol named => MetadataName(named)
				+ (named.TypeArguments.Length == 0 ? string.Empty : "<" + string.Join(",", named.TypeArguments.Select(Normalize)) + ">"),
			_ => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
		};

		/// <summary>
		/// The namespace- or containing-type-qualified name of <paramref name="type"/>, without its own type
		/// arguments. A nested type's containing type is normalized recursively with its own (actual, not original
		/// definition) type arguments, so <c>Outer&lt;int&gt;.Inner</c> and <c>Outer&lt;string&gt;.Inner</c> key
		/// differently.
		/// </summary>
		private static string MetadataName(INamedTypeSymbol type) =>
			type.ContainingType is { } containing
				? Normalize(containing) + "+" + type.MetadataName
				: (type.ContainingNamespace is null || type.ContainingNamespace.IsGlobalNamespace ? string.Empty : type.ContainingNamespace.ToDisplayString() + ".") + type.MetadataName;

		private static OperatorSpec Describe(
			IMethodSymbol method,
			string key,
			bool orderedReceiver,
			INamedTypeSymbol orderedSequence,
			string targetClass)
		{
			var receiverType = (INamedTypeSymbol)method.Parameters[0].Type;
			var returnType = (INamedTypeSymbol)method.ReturnType;
			bool orderedResult = SymbolEqualityComparer.Default.Equals(returnType.OriginalDefinition, orderedSequence);

			string? reason = NotGeneratableReason(method, orderedReceiver, orderedResult, receiverType, returnType);
			OperatorShape shape = reason is not null ? OperatorShape.NotGeneratable
				: orderedResult ? OperatorShape.WrapOrdered
				: OperatorShape.Wrap;

			string pagedReturn = orderedResult
				? "global::System.Collections.Generic.IOrderedAsyncPagedEnumerable<"
				: "global::System.Collections.Generic.IAsyncPagedEnumerable<";

			return new OperatorSpec(
				method.Name,
				key,
				new([.. method.TypeParameters.Select(static t => Escape(t.Name))]),
				new([.. method.TypeParameters.Select(Constraint).OfType<string>()]),
				pagedReturn + returnType.TypeArguments[0].ToDisplayString(_typeFormat) + ">",
				Escape(method.Parameters[0].Name),
				"global::System.Collections.Generic.IAsyncPagedEnumerable<" + receiverType.TypeArguments[0].ToDisplayString(_typeFormat) + ">",
				new([.. method.Parameters.Skip(1).Select(static p => new ParameterSpec(Escape(p.Name), p.Type.ToDisplayString(_typeFormat), DefaultValue(p), p.IsParams))]),
				Cref(method),
				shape,
				reason,
				targetClass);
		}

		private static string? NotGeneratableReason(
			IMethodSymbol method,
			bool orderedReceiver,
			bool orderedResult,
			INamedTypeSymbol receiverType,
			INamedTypeSymbol returnType)
		{
			if (orderedReceiver)
			{
				return "its receiver is IOrderedAsyncEnumerable<T>, which IOrderedAsyncPagedEnumerable<T> does not implement";
			}

			if (orderedResult && !SymbolEqualityComparer.Default.Equals(receiverType.TypeArguments[0], returnType.TypeArguments[0]))
			{
				return "it returns an ordered sequence of another element type";
			}

			foreach (IParameterSymbol parameter in method.Parameters)
			{
				if (parameter.RefKind != RefKind.None)
				{
					return $"parameter '{parameter.Name}' is passed by reference";
				}

				if (parameter.ScopedKind != ScopedKind.None)
				{
					return $"parameter '{parameter.Name}' is scoped";
				}

				if (parameter.Type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer)
				{
					return $"parameter '{parameter.Name}' has a pointer type";
				}

				AttributeData? attribute = parameter.GetAttributes().FirstOrDefault(static a =>
					!_neutralAttributes.Contains(a.AttributeClass?.ToDisplayString() ?? string.Empty));
				if (attribute is not null)
				{
					return $"parameter '{parameter.Name}' carries [{attribute.AttributeClass?.Name}]";
				}
			}

			return null;
		}

		private static string? Constraint(ITypeParameterSymbol parameter)
		{
			var parts = new List<string>();

			if (parameter.HasReferenceTypeConstraint)
			{
				parts.Add(parameter.ReferenceTypeConstraintNullableAnnotation == NullableAnnotation.Annotated ? "class?" : "class");
			}
			else if (parameter.HasUnmanagedTypeConstraint)
			{
				parts.Add("unmanaged");
			}
			else if (parameter.HasValueTypeConstraint)
			{
				parts.Add("struct");
			}
			else if (parameter.HasNotNullConstraint)
			{
				parts.Add("notnull");
			}

			parts.AddRange(parameter.ConstraintTypes.Select(static t => t.ToDisplayString(_typeFormat)));

			if (parameter.HasConstructorConstraint)
			{
				parts.Add("new()");
			}

			if (parameter.AllowsRefLikeType)
			{
				parts.Add("allows ref struct");
			}

			return parts.Count == 0 ? null : "where " + Escape(parameter.Name) + " : " + string.Join(", ", parts);
		}

		private static string? DefaultValue(IParameterSymbol parameter)
		{
			if (!parameter.HasExplicitDefaultValue)
			{
				return null;
			}

			object? value = parameter.ExplicitDefaultValue;
			if (value is null)
			{
				return parameter.Type.IsReferenceType || parameter.Type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
					? "null"
					: "default";
			}

			string literal = SymbolDisplay.FormatPrimitive(value, quoteStrings: true, useHexadecimalNumbers: false) ?? "default";
			return parameter.Type.TypeKind == TypeKind.Enum
				? "(" + parameter.Type.ToDisplayString(_typeFormat) + ")(" + literal + ")"
				: literal;
		}

		private static string Cref(IMethodSymbol method) =>
			method.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "." + method.Name
			+ (method.TypeParameters.Length == 0 ? string.Empty : "{" + string.Join(", ", method.TypeParameters.Select(static t => t.Name)) + "}")
			+ "(" + string.Join(", ", method.Parameters.Select(static p => CrefType(p.Type))) + ")";

		private static string CrefType(ITypeSymbol type) => type switch
		{
			ITypeParameterSymbol parameter => parameter.Name,
			IArrayTypeSymbol array => CrefType(array.ElementType) + "[" + new string(',', array.Rank - 1) + "]",
			INamedTypeSymbol { IsGenericType: true } named =>
				(named.ContainingType is { } containing
					? CrefType(containing) + "."
					: "global::" + (named.ContainingNamespace.IsGlobalNamespace ? string.Empty : named.ContainingNamespace.ToDisplayString() + "."))
				+ named.Name + "{" + string.Join(", ", named.TypeArguments.Select(CrefType)) + "}",
			_ => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
		};

		private static string Escape(string name) =>
			SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;
	}
}
