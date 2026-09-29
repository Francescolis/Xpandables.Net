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
namespace System.Data;

/// <summary>Which side of a string <see cref="SqlDialectDefinition.WriteTrim"/> removes characters from.</summary>
public enum SqlTrimKind
{
	/// <summary><see cref="string.Trim()"/>: both sides.</summary>
	Both,

	/// <summary><see cref="string.TrimStart()"/>: the leading characters.</summary>
	Start,

	/// <summary><see cref="string.TrimEnd()"/>: the trailing characters.</summary>
	End,
}

/// <summary>Which string test <see cref="SqlDialectDefinition.WriteLike"/> translates.</summary>
public enum SqlLikeKind
{
	/// <summary><see cref="string.Contains(string)"/>.</summary>
	Contains,

	/// <summary><see cref="string.StartsWith(string)"/>.</summary>
	StartsWith,

	/// <summary><see cref="string.EndsWith(string)"/>.</summary>
	EndsWith,
}

/// <summary>Which bitwise operator <see cref="SqlDialectDefinition.WriteBitwise"/> translates.</summary>
public enum SqlBitwiseKind
{
	/// <summary><c>&amp;</c>.</summary>
	And,

	/// <summary><c>|</c>.</summary>
	Or,

	/// <summary><c>^</c>.</summary>
	ExclusiveOr,
}
