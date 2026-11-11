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
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace System.Events.DomainEvents;

/// <summary>
/// A position in the event store's commit order: read it from <see cref="EnvelopeResult.Position"/> and give it back to
/// read or subscribe after it.
/// </summary>
/// <remarks>The position is opaque: its parts depend on the database (SQL Server: the row's <c>rowversion</c>; PostgreSQL:
/// the writing transaction's id, then the sequence; SQLite: the sequence). Positions compare in commit order and
/// round-trip through <see cref="ToString"/> and <see cref="Parse"/>, to be stored as text. <see cref="Start"/>, the
/// default value, is before every event. System.Text.Json writes it as that text
/// (<see cref="EventPositionJsonConverter"/>).</remarks>
[JsonConverter(typeof(EventPositionJsonConverter))]
public readonly record struct EventPosition : IComparable<EventPosition>
{
	internal EventPosition(long commit, long sequence)
	{
		Commit = commit;
		Sequence = sequence;
	}

	/// <summary>Gets the position before every event (the default value).</summary>
	public static EventPosition Start => default;

	/// <summary>The commit part: the token the database orders commits by.</summary>
	internal long Commit { get; }

	/// <summary>The sequence part: the row's sequence.</summary>
	internal long Sequence { get; }

	/// <inheritdoc/>
	public int CompareTo(EventPosition other)
	{
		int commit = Commit.CompareTo(other.Commit);
		return commit != 0 ? commit : Sequence.CompareTo(other.Sequence);
	}

	/// <summary>Returns the position as text, for <see cref="Parse"/>.</summary>
	/// <returns>The text.</returns>
	public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Commit}:{Sequence}");

	/// <summary>Reads a position written by <see cref="ToString"/>.</summary>
	/// <param name="value">The text.</param>
	/// <returns>The position.</returns>
	/// <exception cref="FormatException"><paramref name="value"/> is not a position.</exception>
	public static EventPosition Parse(string value) =>
		TryParse(value, out EventPosition position)
			? position
			: throw new FormatException($"'{value}' is not an event position.");

	/// <summary>Tries to read a position written by <see cref="ToString"/>.</summary>
	/// <param name="value">The text.</param>
	/// <param name="position">The position, when the text is one.</param>
	/// <returns><see langword="true"/> when <paramref name="value"/> is a position.</returns>
	public static bool TryParse([NotNullWhen(true)] string? value, out EventPosition position)
	{
		position = default;
		if (value is null)
		{
			return false;
		}

		int separator = value.IndexOf(':', StringComparison.Ordinal);
		if (separator <= 0
			|| !long.TryParse(value.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out long commit)
			|| !long.TryParse(value.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out long sequence))
		{
			return false;
		}

		position = new EventPosition(commit, sequence);
		return true;
	}

	/// <summary>Whether <paramref name="left"/> is before <paramref name="right"/>.</summary>
	public static bool operator <(EventPosition left, EventPosition right) => left.CompareTo(right) < 0;

	/// <summary>Whether <paramref name="left"/> is after <paramref name="right"/>.</summary>
	public static bool operator >(EventPosition left, EventPosition right) => left.CompareTo(right) > 0;

	/// <summary>Whether <paramref name="left"/> is before or at <paramref name="right"/>.</summary>
	public static bool operator <=(EventPosition left, EventPosition right) => left.CompareTo(right) <= 0;

	/// <summary>Whether <paramref name="left"/> is after or at <paramref name="right"/>.</summary>
	public static bool operator >=(EventPosition left, EventPosition right) => left.CompareTo(right) >= 0;
}

/// <summary>
/// Writes an <see cref="EventPosition"/> as its text (<see cref="EventPosition.ToString"/>) and reads it back with
/// <see cref="EventPosition.Parse"/>.
/// </summary>
public sealed class EventPositionJsonConverter : JsonConverter<EventPosition>
{
	/// <inheritdoc/>
	/// <exception cref="JsonException">The token is not a string holding a position.</exception>
	public override EventPosition Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
		reader.TokenType == JsonTokenType.String && EventPosition.TryParse(reader.GetString(), out EventPosition position)
			? position
			: throw new JsonException("An event position is a string written by EventPosition.ToString().");

	/// <inheritdoc/>
	public override void Write(Utf8JsonWriter writer, EventPosition value, JsonSerializerOptions options)
	{
		ArgumentNullException.ThrowIfNull(writer);
		writer.WriteStringValue(value.ToString());
	}
}
