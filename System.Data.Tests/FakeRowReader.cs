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
using System.Collections;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace System.Data.Tests;

/// <summary>
/// A reader over rows held as typed columns, as a provider holds them: the typed getters return the stored value without
/// allocating, <see cref="GetValue"/> boxes it and is counted.
/// </summary>
internal sealed class FakeRowReader(string[] names, Type[] types, object?[][] rows) : DbDataReader
{
	private int _row = -1;

	/// <summary>How many times <see cref="GetValue"/> or <see cref="GetValues"/> was called.</summary>
	public int UntypedReads { get; private set; }

	/// <summary>How many times <see cref="GetName"/> was called.</summary>
	public int NameReads { get; private set; }

	public override int FieldCount => names.Length;
	public override object this[int ordinal] => GetValue(ordinal);
	public override object this[string name] => GetValue(GetOrdinal(name));
	public override int RecordsAffected => -1;
	public override bool HasRows => rows.Length > 0;
	public override bool IsClosed => false;
	public override int Depth => 0;

	public override bool Read() => ++_row < rows.Length;
	public override bool NextResult() => false;

	public override string GetName(int ordinal)
	{
		NameReads++;
		return names[ordinal];
	}

	public override int GetOrdinal(string name) => Array.IndexOf(names, name);
	public override Type GetFieldType(int ordinal) => types[ordinal];
	public override string GetDataTypeName(int ordinal) => types[ordinal].Name;
	public override bool IsDBNull(int ordinal) => rows[_row][ordinal] is null;

	public override object GetValue(int ordinal)
	{
		UntypedReads++;
		return Box(rows[_row][ordinal]);
	}

	// A provider boxes the value it holds on every untyped read.
	private static object Box(object? value) => value switch
	{
		null => DBNull.Value,
		bool v => v,
		byte v => v,
		short v => v,
		int v => v,
		long v => v,
		float v => v,
		double v => v,
		decimal v => v,
		DateTime v => v,
		Guid v => v,
		char v => v,
		_ => value,
	};

	public override int GetValues(object[] values)
	{
		UntypedReads++;
		int count = Math.Min(values.Length, names.Length);
		for (int i = 0; i < count; i++)
		{
			values[i] = Box(rows[_row][i]);
		}

		return count;
	}

	// The stored boxes are unboxed, as a provider reads its buffer: no allocation.
	public override bool GetBoolean(int ordinal) => (bool)rows[_row][ordinal]!;
	public override byte GetByte(int ordinal) => (byte)rows[_row][ordinal]!;
	public override short GetInt16(int ordinal) => (short)rows[_row][ordinal]!;
	public override int GetInt32(int ordinal) => (int)rows[_row][ordinal]!;
	public override long GetInt64(int ordinal) => (long)rows[_row][ordinal]!;
	public override float GetFloat(int ordinal) => (float)rows[_row][ordinal]!;
	public override double GetDouble(int ordinal) => (double)rows[_row][ordinal]!;
	public override decimal GetDecimal(int ordinal) => (decimal)rows[_row][ordinal]!;
	public override DateTime GetDateTime(int ordinal) => (DateTime)rows[_row][ordinal]!;
	public override Guid GetGuid(int ordinal) => (Guid)rows[_row][ordinal]!;
	public override string GetString(int ordinal) => (string)rows[_row][ordinal]!;
	public override char GetChar(int ordinal) => throw new NotSupportedException("GetChar is not supported, as on SqlClient.");

	public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();
	public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

	[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Not used.")]
	public override IEnumerator GetEnumerator() => throw new NotSupportedException();
}
