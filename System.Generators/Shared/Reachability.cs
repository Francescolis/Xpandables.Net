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
	/// Whether code generated into <paramref name="compilation"/> — at namespace level, or inside <paramref name="within"/>
	/// when given — can name <paramref name="type"/> and every type argument in it (an internal type of another assembly, a
	/// private type of another type or a file-local type cannot be named).
	/// </summary>
	public static bool IsReachable(ITypeSymbol type, Compilation compilation, ISymbol? within = null) =>
		type switch
		{
			IArrayTypeSymbol array => IsReachable(array.ElementType, compilation, within),
			INamedTypeSymbol named => !IsFileLocal(named)
				&& compilation.IsSymbolAccessibleWithin(named, within ?? compilation.Assembly)
				&& named.TypeArguments.All(argument => IsReachable(argument, compilation, within)),
			_ => true,
		};
}
