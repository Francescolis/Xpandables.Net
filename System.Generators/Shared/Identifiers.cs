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
using Microsoft.CodeAnalysis.CSharp;

namespace System.Generators;

/// <summary>Turns names into C# identifiers for generated types.</summary>
internal static class Identifiers
{
	/// <summary>
	/// Turns a dotted name into one identifier: <c>_</c> becomes <c>__</c> and every other character that cannot appear in
	/// an identifier becomes <c>_</c>, so <c>A.B_C</c> and <c>A_B.C</c> stay distinct; a leading digit is prefixed.
	/// </summary>
	public static string Safe(string name)
	{
		var builder = new System.Text.StringBuilder(name.Length + 4);
		if (name.Length > 0 && char.IsDigit(name[0]))
		{
			_ = builder.Append('_');
		}

		foreach (char character in name)
		{
			_ = character == '_' ? builder.Append("__") : builder.Append(char.IsLetterOrDigit(character) ? character : '_');
		}

		return builder.ToString();
	}

	/// <summary>Writes a member name as an identifier: a keyword (<c>class</c>) is escaped (<c>@class</c>).</summary>
	public static string Member(string name) =>
		SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;
}
