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

using Microsoft.CodeAnalysis;

namespace System.Generators;

/// <summary>
/// Names used in generated code and generated file names.
/// </summary>
internal static class NameHelpers
{
	/// <summary>The fully qualified name of <paramref name="symbol"/>, with <c>global::</c>.</summary>
	public static string FullyQualified(ITypeSymbol symbol) =>
		symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

	/// <summary>
	/// A file name unique to <paramref name="type"/>: its metadata name with namespace and containing types, and
	/// its arity — never two types for one name, whatever their generic parameters.
	/// </summary>
	public static string HintName(INamedTypeSymbol type, string suffix)
	{
		var name = new System.Text.StringBuilder();
		for (ISymbol? current = type; current is INamedTypeSymbol named; current = named.ContainingType)
		{
			name.Insert(0, named.MetadataName.Replace('`', '_'));
			if (named.ContainingType is not null)
			{
				name.Insert(0, '.');
			}
		}

		if (type.ContainingNamespace is { IsGlobalNamespace: false } ns)
		{
			name.Insert(0, ns.ToDisplayString() + ".");
		}

		return name.Append('.').Append(suffix).Append(".g.cs").ToString();
	}

	/// <summary>An identifier made of the letters and digits of <paramref name="text"/> (other characters become _).</summary>
	public static string ToIdentifier(string text)
	{
		var chars = text.ToCharArray();
		for (int i = 0; i < chars.Length; i++)
		{
			if (!char.IsLetterOrDigit(chars[i]))
			{
				chars[i] = '_';
			}
		}

		return chars.Length > 0 && char.IsDigit(chars[0]) ? "_" + new string(chars) : new string(chars);
	}
}
