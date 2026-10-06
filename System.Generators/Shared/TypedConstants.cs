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

namespace System.Generators;

/// <summary>Attributes and their arguments rewritten as the C# that rebuilds them.</summary>
internal static class TypedConstants
{
	private static readonly SymbolDisplayFormat NameFormat = SymbolDisplayFormat.FullyQualifiedFormat;

	/// <summary>
	/// <c>new A(arguments) { Named = value }</c> rebuilding <paramref name="attribute"/>, or <see langword="null"/> when code
	/// generated into <paramref name="compilation"/> (inside <paramref name="within"/> when given) cannot: an inaccessible
	/// type, constructor or settable member, or an argument <see cref="Render"/> cannot write.
	/// </summary>
	public static string? Construction(AttributeData attribute, Compilation compilation, ISymbol? within = null)
	{
		ISymbol scope = within ?? compilation.Assembly;
		if (attribute.AttributeClass is not { } attributeClass
			|| attribute.AttributeConstructor is not { } constructor
			|| !Reachability.IsReachable(attributeClass, compilation, within)
			|| !compilation.IsSymbolAccessibleWithin(constructor, scope))
		{
			return null;
		}

		var arguments = new List<string>();
		foreach (TypedConstant argument in attribute.ConstructorArguments)
		{
			if (Render(argument, compilation, within) is not { } rendered)
			{
				return null;
			}

			arguments.Add(rendered);
		}

		var named = new List<string>();
		foreach (KeyValuePair<string, TypedConstant> argument in attribute.NamedArguments)
		{
			ISymbol? member = null;
			for (INamedTypeSymbol? current = attributeClass; current is not null && member is null; current = current.BaseType)
			{
				member = current.GetMembers(argument.Key).FirstOrDefault();
			}

			bool settable = member switch
			{
				IPropertySymbol { SetMethod: { } setter } => compilation.IsSymbolAccessibleWithin(setter, scope),
				IFieldSymbol { IsReadOnly: false, IsConst: false } field => compilation.IsSymbolAccessibleWithin(field, scope),
				_ => false,
			};

			if (!settable || Render(argument.Value, compilation, within) is not { } rendered)
			{
				return null;
			}

			named.Add(Identifiers.Member(argument.Key) + " = " + rendered);
		}

		string creation = "new " + attributeClass.ToDisplayString(NameFormat) + "(" + string.Join(", ", arguments) + ")";
		return named.Count == 0 ? creation : creation + " { " + string.Join(", ", named) + " }";
	}

	/// <summary>
	/// <paramref name="constant"/> as a C# expression of its own type, so that overload resolution picks the members the
	/// attribute was declared with and the value round-trips exactly; <see langword="null"/> for an erroneous constant or
	/// one naming a type the generated code cannot.
	/// </summary>
	public static string? Render(TypedConstant constant, Compilation compilation, ISymbol? within = null)
	{
		if (constant.Kind == TypedConstantKind.Error)
		{
			return null;
		}

		if (constant.IsNull)
		{
			return constant.Type is { } nullType && Reachability.IsReachable(nullType, compilation, within)
				? "default(" + nullType.ToDisplayString(NameFormat) + ")!"
				: "null";
		}

		switch (constant.Kind)
		{
			case TypedConstantKind.Array:
				if (constant.Type is not IArrayTypeSymbol array || !Reachability.IsReachable(array.ElementType, compilation, within))
				{
					return null;
				}

				var items = new List<string>();
				foreach (TypedConstant item in constant.Values)
				{
					if (Render(item, compilation, within) is not { } rendered)
					{
						return null;
					}

					items.Add(rendered);
				}

				return "new " + array.ElementType.ToDisplayString(NameFormat) + "[] { " + string.Join(", ", items) + " }";

			case TypedConstantKind.Type when constant.Value is INamedTypeSymbol { IsUnboundGenericType: true } unbound:
				// typeof(X<>), typeof(X<,>): the definition with empty type-argument slots.
				INamedTypeSymbol definition = unbound.OriginalDefinition;
				return Reachability.IsReachable(definition, compilation, within) && definition.ContainingType is not { IsGenericType: true }
					? "typeof(" + definition.ToDisplayString(NameFormat.WithGenericsOptions(SymbolDisplayGenericsOptions.None))
						+ "<" + new string(',', definition.Arity - 1) + ">)"
					: null;

			case TypedConstantKind.Type:
				return constant.Value is ITypeSymbol type && Reachability.IsReachable(type, compilation, within)
					? "typeof(" + type.ToDisplayString(NameFormat) + ")"
					: null;

			case TypedConstantKind.Enum:
				return constant.Type is { } enumType && Reachability.IsReachable(enumType, compilation, within)
					&& constant.Value is { } underlying && Number(underlying) is { } value
					? "(" + enumType.ToDisplayString(NameFormat) + ")(" + value + ")"
					: null;

			default:
				return constant.Value switch
				{
					string or char or bool => SymbolDisplay.FormatPrimitive(constant.Value, quoteStrings: true, useHexadecimalNumbers: false),
					{ } number when Number(number) is { } literal =>
						constant.Type is { } numberType ? "(" + numberType.ToDisplayString(NameFormat) + ")(" + literal + ")" : literal,
					_ => null,
				};
		}
	}

	/// <summary>
	/// A number as a literal of its own type, or <see langword="null"/> for a value that is not a number. <c>G9</c> and
	/// <c>G17</c> round-trip a <see cref="float"/> and a <see cref="double"/> on every runtime the compiler runs on, which
	/// the <c>R</c> format of <see cref="SymbolDisplay.FormatPrimitive"/> does not on .NET Framework.
	/// </summary>
	private static string? Number(object value) =>
		value switch
		{
			float single when float.IsNaN(single) => "global::System.Single.NaN",
			float single when float.IsPositiveInfinity(single) => "global::System.Single.PositiveInfinity",
			float single when float.IsNegativeInfinity(single) => "global::System.Single.NegativeInfinity",
			double number when double.IsNaN(number) => "global::System.Double.NaN",
			double number when double.IsPositiveInfinity(number) => "global::System.Double.PositiveInfinity",
			double number when double.IsNegativeInfinity(number) => "global::System.Double.NegativeInfinity",
			float single => single.ToString("G9", CultureInfo.InvariantCulture) + "F",
			double number => number.ToString("G17", CultureInfo.InvariantCulture) + "D",
			decimal number => number.ToString(CultureInfo.InvariantCulture) + "M",
			_ => SymbolDisplay.FormatPrimitive(value, quoteStrings: false, useHexadecimalNumbers: false),
		};
}
