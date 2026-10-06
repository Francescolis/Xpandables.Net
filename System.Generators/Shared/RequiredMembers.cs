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
/// The required members that make <c>new T()</c> (CS9035) or a <c>new()</c> constraint (CS9040) fail unless the
/// constructor is marked <c>[SetsRequiredMembers]</c>.
/// </summary>
internal static class RequiredMembers
{
	private const string SetsRequiredMembersAttribute = "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute";

	/// <summary>
	/// The <c>required</c> members <paramref name="type"/> and its base types declare. The compiler attaches
	/// <c>RequiredMemberAttribute</c> only at emit time, so it is not visible on a source symbol while the generator
	/// runs; <see cref="IPropertySymbol.IsRequired"/> and <see cref="IFieldSymbol.IsRequired"/> are the live equivalents.
	/// </summary>
	public static IEnumerable<ISymbol> Of(INamedTypeSymbol type)
	{
		for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
		{
			foreach (ISymbol member in current.GetMembers())
			{
				if (member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true })
				{
					yield return member;
				}
			}
		}
	}

	/// <summary>True when <paramref name="type"/> or a base type declares a <c>required</c> member.</summary>
	public static bool Any(INamedTypeSymbol type) => Of(type).Any();

	/// <summary>Whether <paramref name="constructor"/> is marked <c>[SetsRequiredMembers]</c>.</summary>
	public static bool SetBy(IMethodSymbol constructor) =>
		constructor.GetAttributes().Any(static attribute =>
			Symbols.IsNamed(attribute.AttributeClass, SetsRequiredMembersAttribute));

	/// <summary>
	/// Whether <paramref name="type"/> satisfies a <c>new()</c> constraint: not abstract, with a public parameterless
	/// constructor (implicit for a struct) that sets the required members, if any.
	/// </summary>
	public static bool SatisfiesNew(INamedTypeSymbol type)
	{
		if (type.IsAbstract)
		{
			return false;
		}

		bool required = Any(type);
		return (type.IsValueType && !required)
			|| type.InstanceConstructors.Any(constructor =>
				constructor.Parameters.IsEmpty
				&& constructor.DeclaredAccessibility == Accessibility.Public
				&& (!required || SetBy(constructor)));
	}
}
