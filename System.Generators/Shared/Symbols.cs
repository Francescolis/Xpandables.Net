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

namespace System.Generators;

/// <summary>The questions the generators ask of symbols.</summary>
internal static class Symbols
{
	private const string AttributeUsageAttribute = "System.AttributeUsageAttribute";

	/// <summary>
	/// Whether <paramref name="type"/> is the top-level type <paramref name="metadataName"/> (<c>System.ObsoleteAttribute</c>,
	/// <c>System.Handlers.IRequest`1</c>), compared segment by segment without formatting the symbol.
	/// </summary>
	public static bool IsNamed(ITypeSymbol? type, string metadataName)
	{
		if (type is null || type.ContainingType is not null)
		{
			return false;
		}

		int end = metadataName.Length;
		int dot = metadataName.LastIndexOf('.');
		if (!Matches(type.MetadataName, metadataName, dot + 1, end))
		{
			return false;
		}

		end = dot;
		for (INamespaceSymbol? ns = type.ContainingNamespace; ns is { IsGlobalNamespace: false }; ns = ns.ContainingNamespace)
		{
			if (end < 0)
			{
				return false;
			}

			dot = metadataName.LastIndexOf('.', end - 1);
			if (!Matches(ns.Name, metadataName, dot + 1, end))
			{
				return false;
			}

			end = dot;
		}

		return end < 0;
	}

	/// <summary>Whether <paramref name="type"/> is <paramref name="baseType"/> or derives from it.</summary>
	public static bool DerivesFrom(INamedTypeSymbol? type, INamedTypeSymbol? baseType)
	{
		for (INamedTypeSymbol? current = type; current is not null && baseType is not null; current = current.BaseType)
		{
			if (SymbolEqualityComparer.Default.Equals(current, baseType))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>Whether <paramref name="type"/> implements <paramref name="contract"/>.</summary>
	public static bool Implements(ITypeSymbol type, INamedTypeSymbol contract) =>
		type.AllInterfaces.Contains(contract, SymbolEqualityComparer.Default);

	/// <summary>The first constructor argument of <paramref name="attribute"/> when it is a string.</summary>
	public static string? FirstStringArgument(AttributeData? attribute) =>
		attribute is { ConstructorArguments.Length: > 0 } ? attribute.ConstructorArguments[0].Value as string : null;

	/// <summary>The <c>[AttributeUsage]</c> of an attribute class (its own or a base's); the defaults otherwise.</summary>
	public static (bool Inherited, bool AllowMultiple) AttributeUsage(INamedTypeSymbol? attributeClass)
	{
		for (INamedTypeSymbol? current = attributeClass; current is not null; current = current.BaseType)
		{
			if (current.GetAttributes().FirstOrDefault(static attribute => IsNamed(attribute.AttributeClass, AttributeUsageAttribute)) is { } usage)
			{
				bool inherited = true;
				bool allowMultiple = false;
				foreach (KeyValuePair<string, TypedConstant> named in usage.NamedArguments)
				{
					if (named.Key == "Inherited" && named.Value.Value is bool isInherited)
					{
						inherited = isInherited;
					}
					else if (named.Key == "AllowMultiple" && named.Value.Value is bool isMultiple)
					{
						allowMultiple = isMultiple;
					}
				}

				return (inherited, allowMultiple);
			}
		}

		return (true, false);
	}

	/// <summary>
	/// Whether generated code can name the types of <paramref name="assembly"/> with <c>global::</c>: false for an assembly
	/// referenced only through an extern alias.
	/// </summary>
	public static bool IsGloballyNamed(Compilation compilation, IAssemblySymbol assembly)
	{
		ImmutableArray<string> aliases = compilation.GetMetadataReference(assembly)?.Properties.Aliases ?? [];
		return aliases.IsEmpty || aliases.Contains("global");
	}

	private static bool Matches(string name, string text, int start, int end) =>
		name.Length == end - start && string.CompareOrdinal(name, 0, text, start, name.Length) == 0;
}
