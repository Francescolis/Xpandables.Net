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
using Microsoft.CodeAnalysis.CSharp;

namespace System.Generators;

/// <summary>
/// The diagnostics a reference to a type raises in generated code: <c>[Obsolete]</c> (CS0612, CS0618 or its
/// <c>DiagnosticId</c>; CS0619 for the error form, which no pragma suppresses) and <c>[Experimental]</c> (its id), on
/// the type, a containing type, a type argument, its module or its assembly.
/// </summary>
internal static class Usage
{
	private const string ObsoleteAttribute = "System.ObsoleteAttribute";
	private const string ExperimentalAttribute = "System.Diagnostics.CodeAnalysis.ExperimentalAttribute";
	private const string ExcludeFromRegistrationAttribute = "ExcludeFromRegistrationAttribute";

	/// <summary>Whether <paramref name="type"/> carries an <c>[ExcludeFromRegistration]</c> attribute — matched by name in any
	/// namespace, so a project without Xpandables.Net can declare its own: the registration generators leave it out.</summary>
	public static bool IsExcludedFromRegistration(ISymbol type) =>
		type.GetAttributes().Any(static attribute => attribute.AttributeClass?.Name == ExcludeFromRegistrationAttribute);

	/// <summary>The ids a <c>#pragma warning disable</c> needs for generated code to reference <paramref name="type"/>, sorted.</summary>
	public static EquatableArray<string> SuppressedIds(ITypeSymbol type)
	{
		var ids = new SortedSet<string>(StringComparer.Ordinal);
		foreach (AttributeData attribute in Attributes(type))
		{
			foreach (string id in Ids(attribute))
			{
				_ = ids.Add(id);
			}
		}

		return ids.ToEquatableArray();
	}

	/// <summary>Whether a reference to <paramref name="type"/> is CS0619 (an error-form <c>[Obsolete]</c>), which no pragma suppresses.</summary>
	public static bool IsErrorObsolete(ITypeSymbol type) => Attributes(type).Any(IsErrorForm);

	/// <summary>The ids a <c>#pragma warning disable</c> needs for generated code to use <paramref name="member"/> (its own
	/// attributes; its type is <see cref="SuppressedIds(ITypeSymbol)"/>), sorted.</summary>
	public static EquatableArray<string> MemberSuppressedIds(ISymbol member) =>
		member.GetAttributes().SelectMany(Ids).Distinct(StringComparer.Ordinal).OrderBy(static id => id, StringComparer.Ordinal).ToEquatableArray();

	/// <summary>Whether a use of <paramref name="member"/> is CS0619 (an error-form <c>[Obsolete]</c> on it).</summary>
	public static bool IsErrorObsoleteMember(ISymbol member) => member.GetAttributes().Any(IsErrorForm);

	/// <summary>Whether <paramref name="type"/> or a containing type carries <c>[Obsolete]</c>, in either form.</summary>
	public static bool IsObsolete(INamedTypeSymbol type)
	{
		for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
		{
			if (current.GetAttributes().Any(static attribute => Symbols.IsNamed(attribute.AttributeClass, ObsoleteAttribute)))
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>The <c>#pragma warning disable</c> line for <paramref name="ids"/>, with its line break; empty for none.</summary>
	public static string Pragma(IEnumerable<string> ids, string newLine)
	{
		string[] sorted = [.. ids.Distinct(StringComparer.Ordinal).OrderBy(static id => id, StringComparer.Ordinal)];
		return sorted.Length == 0 ? string.Empty : "#pragma warning disable " + string.Join(", ", sorted) + newLine;
	}

	private static IEnumerable<AttributeData> Attributes(ITypeSymbol type)
	{
		switch (type)
		{
			case IArrayTypeSymbol array:
				foreach (AttributeData attribute in Attributes(array.ElementType))
				{
					yield return attribute;
				}

				break;

			case INamedTypeSymbol named:
				foreach (AttributeData attribute in named.GetAttributes())
				{
					yield return attribute;
				}

				foreach (ITypeSymbol argument in named.TypeArguments)
				{
					foreach (AttributeData attribute in Attributes(argument))
					{
						yield return attribute;
					}
				}

				if (named.ContainingType is { } container)
				{
					foreach (AttributeData attribute in Attributes(container))
					{
						yield return attribute;
					}
				}
				else
				{
					foreach (AttributeData attribute in named.ContainingModule?.GetAttributes() ?? [])
					{
						yield return attribute;
					}

					foreach (AttributeData attribute in named.ContainingAssembly?.GetAttributes() ?? [])
					{
						yield return attribute;
					}
				}

				break;
		}
	}

	private static IEnumerable<string> Ids(AttributeData attribute)
	{
		if (Symbols.IsNamed(attribute.AttributeClass, ObsoleteAttribute) && !IsErrorForm(attribute))
		{
			if (attribute.NamedArguments.FirstOrDefault(static argument => argument.Key == "DiagnosticId").Value.Value is not string id)
			{
				yield return "CS0612";
				yield return "CS0618";
			}
			else if (SyntaxFacts.IsValidIdentifier(id))
			{
				yield return id;
			}
		}
		else if (Symbols.IsNamed(attribute.AttributeClass, ExperimentalAttribute)
			&& attribute.ConstructorArguments.Length > 0
			&& attribute.ConstructorArguments[0].Value is string id
			&& SyntaxFacts.IsValidIdentifier(id))
		{
			yield return id;
		}
	}

	private static bool IsErrorForm(AttributeData attribute) =>
		Symbols.IsNamed(attribute.AttributeClass, ObsoleteAttribute)
		&& attribute.ConstructorArguments.Length == 2
		&& attribute.ConstructorArguments[1].Value is true;
}
