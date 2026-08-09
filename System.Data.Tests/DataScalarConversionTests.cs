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
using System.Data.Common;
using System.Globalization;

namespace System.Data.Tests;

/// <summary>
/// Covers scalar mapping after the general reflection conversion engine was removed from that path.
/// </summary>
/// <remarks>
/// <para>Scalar mapping used to call <c>ChangeTypeNullable(value, resultType, culture)</c> — an engine built for
/// collections, dictionaries and dynamic objects that reaches <c>MakeGenericType</c>,
/// <c>Activator.CreateInstance</c>, <c>TypeDescriptor.GetConverter</c> and reflection-based <c>JsonSerializer</c>.
/// None of that is reachable for a scalar, and none of it survives AOT compilation, yet IL2026/IL3050/IL2072 were
/// suppressed unconditionally with <c>Justification = "&lt;Pending&gt;"</c>.</para>
/// <para>These tests pin the shapes ADO.NET providers actually return, which is where a narrower conversion could
/// plausibly regress: widened integers, a Guid arriving as text or bytes, and a date arriving as
/// <see cref="DateTime"/>.</para>
/// </remarks>
public sealed class DataScalarConversionTests
{
    private readonly DataSqlMapper _mapper = new();

    private static DbDataReader CreateTypedReader(string columnName, Type columnType, object value)
    {
        var table = new DataTable();
        table.Columns.Add(columnName, columnType);
        table.Rows.Add(value);

        var reader = new DataTableReader(table);
        reader.Read();
        return reader;
    }

    [Fact]
    public void Int64Column_WidensToInt32()
    {
        // SQLite returns Int64 for every integer column, so an int property is the common case, not an edge one.
        using DbDataReader reader = CreateTypedReader("Value", typeof(long), 42L);

        Assert.Equal(42, _mapper.MapToResult<int>(reader));
    }

    [Fact]
    public void GuidStoredAsText_Parses()
    {
        Guid expected = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        using DbDataReader reader = CreateTypedReader("Value", typeof(string), expected.ToString());

        Assert.Equal(expected, _mapper.MapToResult<Guid>(reader));
    }

    [Fact]
    public void GuidStoredAsBytes_Parses()
    {
        Guid expected = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        using DbDataReader reader = CreateTypedReader("Value", typeof(byte[]), expected.ToByteArray());

        Assert.Equal(expected, _mapper.MapToResult<Guid>(reader));
    }

    [Fact]
    public void GuidStoredAsGuid_PassesThrough()
    {
        Guid expected = Guid.NewGuid();
        using DbDataReader reader = CreateTypedReader("Value", typeof(Guid), expected);

        Assert.Equal(expected, _mapper.MapToResult<Guid>(reader));
    }

    [Fact]
    public void DateTimeColumn_ConvertsToDateTimeOffset_TreatingAnUnspecifiedKindAsUtc()
    {
        // DataTable stores DateTime with DateTimeKind.Unspecified, which is also what most ADO.NET
        // providers return. Binding that to the server's local offset would make the same row read
        // differently in two time zones, so an unspecified kind is taken as UTC.
        DateTime stamp = new(2026, 8, 9, 13, 45, 30);
        using DbDataReader reader = CreateTypedReader("Value", typeof(DateTime), stamp);

        DateTimeOffset mapped = _mapper.MapToResult<DateTimeOffset>(reader);

        Assert.Equal(TimeSpan.Zero, mapped.Offset);
        Assert.Equal(stamp, mapped.UtcDateTime);
    }

    [Fact]
    public void EnumStoredAsNumber_Converts()
    {
        using DbDataReader reader = CreateTypedReader("Value", typeof(int), 1);

        Assert.Equal(SampleRank.Gold, _mapper.MapToResult<SampleRank>(reader));
    }

    [Fact]
    public void EnumStoredAsText_Converts()
    {
        using DbDataReader reader = CreateTypedReader("Value", typeof(string), "Gold");

        Assert.Equal(SampleRank.Gold, _mapper.MapToResult<SampleRank>(reader));
    }

    [Fact]
    public void DbNull_YieldsDefault()
    {
        using DbDataReader reader = CreateTypedReader("Value", typeof(string), DBNull.Value);

        Assert.Null(_mapper.MapToResult<string>(reader));
        Assert.Equal(0, _mapper.MapToResult<int>(reader));
    }

    [Fact]
    public void NullableTarget_UnwrapsBeforeConverting()
    {
        using DbDataReader reader = CreateTypedReader("Value", typeof(long), 7L);

        Assert.Equal(7, _mapper.MapToResult<int?>(reader));
    }

    [Fact]
    public void CompositeTarget_FailsWithAnActionableMessage()
    {
        using DbDataReader reader = CreateTypedReader("Value", typeof(string), "a,b,c");

        // The removed engine split a text column on commas to fill a collection property, and
        // deserialized any value merely starting with '{' or '[' into the target type inside a
        // catch-all. Both silently corrupted ordinary text. This now fails, and says why.
        InvalidCastException exception = Assert.Throws<InvalidCastException>(
            () => _mapper.MapToScalar<List<string>>(reader));

        Assert.Contains("scalar", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TextColumnLookingLikeJson_StaysText()
    {
        using DbDataReader reader = CreateTypedReader("Value", typeof(string), "{not actually json");

        // Previously this was fed to JsonSerializer.Deserialize purely because it started with '{'.
        Assert.Equal("{not actually json", _mapper.MapToScalar<string>(reader));
    }

    [Fact]
    public void DecimalStoredAsText_ParsesInvariantlyRegardlessOfAmbientCulture()
    {
        CultureInfo original = CultureInfo.CurrentCulture;

        try
        {
            // A database value carries no culture. Reading it under the server's ambient culture makes the
            // same row deserialise differently on a de-DE host, which is a data-corruption bug, not a
            // formatting one.
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            using DbDataReader reader = CreateTypedReader("Value", typeof(string), "1.5");

            Assert.Equal(1.5m, _mapper.MapToResult<decimal>(reader));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}

public enum SampleRank
{
    Bronze = 0,
    Gold = 1
}
