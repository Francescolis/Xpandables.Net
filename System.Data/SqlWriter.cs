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
using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace System.Data;

/// <summary>
/// The buffer a SQL statement is written into, once, from start to end. Dialect hooks write their SQL into it
/// (<see cref="SqlDialectDefinition"/>). A statement's build time is therefore linear in its size: no piece of text is
/// copied into the one enclosing it.
/// </summary>
public sealed partial class SqlWriter
{
	private const int NotWritten = -1;
	private const int Writing = -2;
	private const int Discarded = -3;

	[ThreadStatic]
	private static StringBuilder? _cachedText;

	private readonly List<Entry> _fragments = [];

	// The indexes of the written fragments, in the order they finished. A fragment finishes at the end of the text, and
	// discarding cuts the text: the fragments a discard reaches are always the last ones finished.
	private readonly List<int> _completed = [];
	private readonly bool _bindsByPosition;
	private readonly int _maxParameters;
	private readonly SqlDialect _dialect;
	private StringBuilder _text;

	/// <summary>Initializes a writer for one statement of the dialect <paramref name="definition"/>.</summary>
	/// <param name="definition">The dialect whose parameter prefix the writer uses.</param>
	/// <exception cref="ArgumentNullException"><paramref name="definition"/> is <see langword="null"/>.</exception>
	public SqlWriter(SqlDialectDefinition definition)
	{
		ArgumentNullException.ThrowIfNull(definition);
		DataSqlBuilder.ForgetTranslation();
		ParameterPrefix = definition.ParameterPrefix;
		_bindsByPosition = definition.BindsParametersByPosition;
		_maxParameters = definition.MaxParametersPerCommand;
		_dialect = definition.Dialect;
		Parameters = [];
		_text = _cachedText ?? new StringBuilder(256);
		_cachedText = null;
	}

	internal string ParameterPrefix { get; }

	internal List<SqlParameter> Parameters { get; }

	internal int Length => _text.Length;

	/// <summary>The current point of the statement: its length and the number of parameters declared so far.</summary>
	internal Mark Position => new(_text.Length, Parameters.Count);

	/// <summary>Appends SQL text.</summary>
	/// <param name="text">The text.</param>
	/// <returns>This writer.</returns>
	public SqlWriter Write(string text)
	{
		ArgumentNullException.ThrowIfNull(text);
		_text.Append(text);
		return this;
	}

	/// <summary>Appends one character.</summary>
	/// <param name="value">The character.</param>
	/// <returns>This writer.</returns>
	public SqlWriter Write(char value)
	{
		_text.Append(value);
		return this;
	}

	/// <summary>Appends an integer, formatted with the invariant culture.</summary>
	/// <param name="value">The integer.</param>
	/// <returns>This writer.</returns>
	public SqlWriter Write(int value) => Write(value.ToString(CultureInfo.InvariantCulture));

	/// <summary>
	/// Appends a fragment. The first write translates it here; a later write copies the text the first one produced, so
	/// its parameters are declared once — except for a dialect binding by position
	/// (<see cref="SqlDialectDefinition.BindsParametersByPosition"/>), where the copy declares parameters of its own.
	/// </summary>
	/// <param name="fragment">A fragment the builder handed to the hook writing this statement.</param>
	/// <returns>This writer.</returns>
	public SqlWriter Write(SqlFragment fragment)
	{
		if (!ReferenceEquals(fragment.Owner, this))
		{
			throw new ArgumentException("The fragment belongs to another statement.", nameof(fragment));
		}

		Entry entry = _fragments[fragment.Index];
		switch (entry.Start)
		{
			case >= 0:
				if (_bindsByPosition)
				{
					CopyRenumbered(entry);
				}
				else
				{
					CopyWithin(entry.Start, entry.Length);
				}

				return this;
			case Writing:
				throw new InvalidOperationException("A fragment cannot contain itself.");
			case Discarded:
				throw new InvalidOperationException("The fragment was written in text that was discarded.");
		}

		int start = _text.Length;
		_fragments[fragment.Index] = entry with { Start = Writing };
		if (entry.Text is not null)
		{
			Write(entry.Text);
		}
		else
		{
			entry.Render!(this);
		}

		_fragments[fragment.Index] = entry with { Start = start, Length = _text.Length - start };
		_completed.Add(fragment.Index);
		return this;
	}

	/// <summary>
	/// Declares a parameter and appends its placeholder. Parameters are named in the order their placeholders are written:
	/// <paramref name="create"/> receives the name and must return a parameter with that name.
	/// </summary>
	/// <param name="create">Builds the parameter from its name.</param>
	/// <returns>This writer.</returns>
	public SqlWriter WriteParameter(Func<string, SqlParameter> create) => Write(ParameterReference(create));

	/// <summary>
	/// Appends <c>(column IN (@p0, @p1, …))</c>, split into <c>OR</c>-ed lists of at most <paramref name="batchSize"/>
	/// values, with one parameter per value, typed like the column.
	/// </summary>
	/// <param name="column">The column.</param>
	/// <param name="values">The values.</param>
	/// <param name="batchSize">The most values in one list.</param>
	/// <returns>This writer.</returns>
	public SqlWriter WriteInLists(SqlFragment column, SqlValueSet values, int batchSize)
	{
		ArgumentNullException.ThrowIfNull(values);
		ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);

		// NOT composition stays correct: the builder wraps this in (NOT ...), and NOT (A OR B) is (NOT A) AND (NOT B).
		bool batched = values.Values.Count > batchSize;
		if (batched)
		{
			Write('(');
		}

		for (int offset = 0; offset < values.Values.Count; offset += batchSize)
		{
			if (offset > 0)
			{
				Write(" OR ");
			}

			Write('(').Write(column).Write(" IN (");
			int count = Math.Min(batchSize, values.Values.Count - offset);
			for (int i = 0; i < count; i++)
			{
				if (i > 0)
				{
					Write(", ");
				}

				Write(AddParameter(values.CreateParameter(NextParameterName, values.Values[offset + i])));
			}

			Write("))");
		}

		if (batched)
		{
			Write(')');
		}

		return this;
	}

	/// <summary>Creates a fragment of fixed text, written where the fragment is written.</summary>
	/// <param name="text">The SQL text of the fragment.</param>
	/// <returns>The fragment.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
	public SqlFragment Literal(string text)
	{
		ArgumentNullException.ThrowIfNull(text);
		return Add(new Entry(text, null, NotWritten, 0));
	}

	internal SqlFragment Defer(Action<SqlWriter> render) => Add(new Entry(null, render, NotWritten, 0));

	/// <summary>Declares a parameter now and returns its placeholder, for text the caller writes later (INSERT rows, paging values).</summary>
	internal string ParameterReference(Func<string, SqlParameter> create)
	{
		ArgumentNullException.ThrowIfNull(create);
		return AddParameter(create(NextParameterName));
	}

	/// <summary>The name the next parameter declared takes.</summary>
	internal string NextParameterName => ParameterNames.Name(Parameters.Count);

	/// <summary>Declares <paramref name="parameter"/>, named <see cref="NextParameterName"/>, and returns its placeholder.</summary>
	internal string AddParameter(in SqlParameter parameter)
	{
		int index = Parameters.Count;
		if (!ParameterNames.Names(parameter.Name, index))
		{
			throw new ArgumentException($"The parameter must be named '{ParameterNames.Name(index)}', the name it was given.", nameof(parameter));
		}

		Parameters.Add(parameter);
		return ParameterNames.Reference(ParameterPrefix, index, parameter.Name);
	}

	/// <summary>The parameter names (<c>p0</c>, <c>p1</c>…) and their placeholders, made once for the first indexes.</summary>
	private static class ParameterNames
	{
		private const int Cached = 4096;
		private static readonly string?[] _names = new string?[Cached];
		private static readonly ConcurrentDictionary<string, string?[]> _references = new(StringComparer.Ordinal);

		public static string Name(int index) =>
			index >= Cached ? Create(index)
			: _names[index] ??= Create(index);

		/// <summary>Whether <paramref name="name"/> is the name of the parameter at <paramref name="index"/>, read without allocating.</summary>
		public static bool Names(string? name, int index)
		{
			if (index < Cached)
			{
				return string.Equals(name, Name(index), StringComparison.Ordinal);
			}

			Span<char> expected = stackalloc char[12];
			expected[0] = 'p';
			return index.TryFormat(expected[1..], out int written, provider: CultureInfo.InvariantCulture)
				&& name is not null
				&& name.AsSpan().SequenceEqual(expected[..(written + 1)]);
		}

		/// <summary>The placeholder of the parameter named <paramref name="name"/> at <paramref name="index"/>.</summary>
		public static string Reference(string prefix, int index, string name)
		{
			if (index >= Cached)
			{
				return prefix + name;
			}

			string?[] references = _references.GetOrAdd(prefix, static _ => new string?[Cached]);
			return references[index] ??= prefix + name;
		}

		private static string Create(int index) => string.Create(CultureInfo.InvariantCulture, $"p{index}");
	}

	internal bool IsZeroLiteral(int index) => _fragments[index].Text == "0";

	/// <summary>Returns whether the text written from <paramref name="start"/> to the end is exactly <paramref name="text"/>.</summary>
	internal bool SpanEquals(int start, string text)
	{
		if (_text.Length - start != text.Length)
		{
			return false;
		}

		for (int i = 0; i < text.Length; i++)
		{
			if (_text[start + i] != text[i])
			{
				return false;
			}
		}

		return true;
	}

	/// <summary>Removes the text from <paramref name="length"/> on. A fragment written there can no longer be written.</summary>
	internal void Truncate(int length)
	{
		_text.Length = length;
		DiscardFrom(length);
	}

	/// <summary>
	/// Discards the text written since <paramref name="mark"/> and the parameters declared since: those are named only in
	/// that text, and a parameter no placeholder names is rejected by some providers (ODP.NET binding by name).
	/// </summary>
	internal void DiscardTo(Mark mark)
	{
		Truncate(mark.Length);
		Parameters.RemoveRange(mark.Parameters, Parameters.Count - mark.Parameters);
	}

	/// <summary>Returns the text from <paramref name="start"/> to the end and removes it.</summary>
	internal string Cut(int start)
	{
		string text = _text.ToString(start, _text.Length - start);
		Truncate(start);
		return text;
	}

	/// <summary>Removes <paramref name="count"/> characters at <paramref name="index"/>. Only for the rare case where an opening parenthesis turns out unneeded.</summary>
	internal void RemoveAt(int index, int count)
	{
		_ = _text.Remove(index, count);
		DiscardFrom(index);
	}

	/// <summary>Completes the statement: its text and the parameters its placeholders name.</summary>
	internal SqlQueryResult ToResult()
	{
		DataSqlBuilder.ForgetTranslation();

		// SQL Server counts the statement text as one more parameter: a statement carries fewer than the limit.
		if (Parameters.Count >= _maxParameters)
		{
			throw new InvalidOperationException(
				$"The statement has {Parameters.Count} parameters; the {_dialect} limit is {_maxParameters} per command and a statement must stay below it. " +
				"Pass fewer values (a Contains list), split the operation, or stage the values in a table.");
		}

		string sql = _text.ToString();
		if (_text.Capacity <= 16 * 1024)
		{
			_ = _text.Clear();
			_cachedText = _text;
		}

		_text = new StringBuilder(0);
		return new SqlQueryResult(sql, Parameters);
	}

	/// <inheritdoc/>
	public override string ToString() => _text.ToString();

	private SqlFragment Add(Entry entry)
	{
		_fragments.Add(entry);
		return new SqlFragment(this, _fragments.Count - 1);
	}

	/// <summary>
	/// Writes a fragment again for a provider binding parameters by position: each placeholder of the copy declares a
	/// parameter of its own (the same value and compiled-query slot) under a new name, so no placeholder is written twice
	/// — whether the fragment declared the parameter or holds one declared before it (a paging slot's literal).
	/// </summary>
	private void CopyRenumbered(Entry entry)
	{
		string text = _text.ToString(entry.Start, entry.Length);
		_ = Write(Placeholder().Replace(text, match =>
		{
			// A placeholder is the prefix and "p" followed by the index of the parameter it names.
			ReadOnlySpan<char> digits = match.ValueSpan[(ParameterPrefix.Length + 1)..];
			if (!match.Value.StartsWith(ParameterPrefix, StringComparison.Ordinal)
				|| !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int index)
				|| index >= Parameters.Count
				|| !string.Equals(ParameterPrefix + Parameters[index].Name, match.Value, StringComparison.Ordinal))
			{
				return match.Value;
			}

			return AddParameter(Parameters[index] with { Name = NextParameterName });
		}));
	}

	[GeneratedRegex(@"[:@]p\d+\b", RegexOptions.CultureInvariant)]
	private static partial Regex Placeholder();

	private void CopyWithin(int start, int length)
	{
		char[] buffer = ArrayPool<char>.Shared.Rent(length);
		try
		{
			_text.CopyTo(start, buffer, 0, length);
			_ = _text.Append(buffer, 0, length);
		}
		finally
		{
			ArrayPool<char>.Shared.Return(buffer);
		}
	}

	private void DiscardFrom(int position)
	{
		// Finished fragments end in increasing order, so the ones the cut reaches are on top: each is visited once.
		while (_completed.Count > 0)
		{
			int index = _completed[^1];
			Entry entry = _fragments[index];
			if (entry.Start < position && entry.Start + entry.Length <= position)
			{
				return;
			}

			_fragments[index] = entry with { Start = Discarded };
			_completed.RemoveAt(_completed.Count - 1);
		}
	}

	/// <summary>A point of the statement, to come back to with <see cref="DiscardTo"/>.</summary>
	internal readonly record struct Mark(int Length, int Parameters);

	private readonly record struct Entry(string? Text, Action<SqlWriter>? Render, int Start, int Length);
}
