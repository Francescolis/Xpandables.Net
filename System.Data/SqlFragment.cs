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

/// <summary>
/// A piece of SQL handed to a dialect hook, such as an operand. The hook writes it with <see cref="SqlWriter.Write(SqlFragment)"/>:
/// the first write translates it in place, and a later write copies the text already written, so a hook may use an
/// operand twice at no extra cost and without adding its parameters twice. Only the SQL builder creates fragments.
/// </summary>
public readonly struct SqlFragment : IEquatable<SqlFragment>
{
	internal SqlFragment(SqlWriter owner, int index)
	{
		Owner = owner;
		Index = index;
	}

	internal SqlWriter? Owner { get; }

	internal int Index { get; }

	/// <summary>Gets whether the fragment is the literal <c>0</c>: a paging value written in the query, not a parameter.</summary>
	public bool IsLiteralZero => Owner is not null && Owner.IsZeroLiteral(Index);

	/// <inheritdoc/>
	public bool Equals(SqlFragment other) => ReferenceEquals(Owner, other.Owner) && Index == other.Index;

	/// <inheritdoc/>
	public override bool Equals(object? obj) => obj is SqlFragment other && Equals(other);

	/// <inheritdoc/>
	public override int GetHashCode() => HashCode.Combine(Owner, Index);

	/// <summary>Compares two fragments.</summary>
	public static bool operator ==(SqlFragment left, SqlFragment right) => left.Equals(right);

	/// <summary>Compares two fragments.</summary>
	public static bool operator !=(SqlFragment left, SqlFragment right) => !left.Equals(right);
}
