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

/// <summary>Whether code generated into a compilation can name a symbol.</summary>
internal static class Reachability
{
	/// <summary>
	/// Whether <paramref name="type"/> or a type containing it is file-local: only a top-level type carries the
	/// <c>file</c> modifier, and a type nested in one is as unreachable.
	/// </summary>
	public static bool IsFileLocal(INamedTypeSymbol type)
	{
		for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
		{
			if (current.IsFileLocal)
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// Whether generated code in <paramref name="compilation"/>'s assembly can name <paramref name="type"/> and every type
	/// argument in it (an internal type of another assembly, a private or file-local type are not).
	/// </summary>
	public static bool IsReachable(ITypeSymbol type, Compilation compilation) =>
		type switch
		{
			IArrayTypeSymbol array => IsReachable(array.ElementType, compilation),
			INamedTypeSymbol named => !IsFileLocal(named)
				&& compilation.IsSymbolAccessibleWithin(named, compilation.Assembly)
				&& named.TypeArguments.All(argument => IsReachable(argument, compilation)),
			ITypeParameterSymbol => true,
			_ => true,
		};

	/// <summary>Whether generated code in <paramref name="compilation"/>'s assembly can call <paramref name="symbol"/>.</summary>
	public static bool IsReachable(ISymbol symbol, Compilation compilation) =>
		compilation.IsSymbolAccessibleWithin(symbol, compilation.Assembly)
		&& (symbol.ContainingType is null || IsReachable(symbol.ContainingType, compilation));
}
