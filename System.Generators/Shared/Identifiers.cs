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
namespace System.Generators;

/// <summary>Turns names into C# identifiers for generated types.</summary>
internal static class Identifiers
{
	/// <summary>Replaces every character that cannot appear in an identifier with <c>_</c>, and prefixes a leading digit.</summary>
	public static string Safe(string name)
	{
		char[] characters = name.ToCharArray();
		for (int i = 0; i < characters.Length; i++)
		{
			if (!char.IsLetterOrDigit(characters[i]))
			{
				characters[i] = '_';
			}
		}

		return characters.Length > 0 && char.IsDigit(characters[0]) ? "_" + new string(characters) : new string(characters);
	}
}
