using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;

using Microsoft.Data.Sqlite;

namespace System.Data.Tests;

/// <summary>
/// The readers generated for <see cref="DataRecordAttribute"/> types read the same values as the reflection mapper
/// they replace, over the result-set shapes it handled.
/// </summary>
public sealed class DataRecordGenerationTests
{
	public enum ParityColor
	{
		Red = 1,
		Blue = 2,
	}

	[DataRecord]
	public sealed class ParityNote
	{
		public int Id { get; set; }

		public string Text { get; set; } = "";
	}

	[DataRecord]
	public sealed record ParityPair(int Id, string Text);

	[DataRecord]
	public sealed class ParityWide
	{
		public ParityWide(int id, string text, int missing)
		{
			Id = id;
			Text = text;
			Missing = missing;
		}

		public ParityWide(int id, string text)
		{
			Id = id;
			Text = text;
		}

		public int Id { get; }

		public string Text { get; }

		public int Missing { get; }
	}

	[DataRecord]
	public sealed class ParityRenamed
	{
		public int Id { get; set; }

		[Column("note_text")]
		public string Text { get; set; } = "";
	}

	[DataRecord]
	public sealed class ParityNullable
	{
		public int Id { get; set; }

		public int? Age { get; set; }
	}

	[DataRecord]
	public sealed class ParityEnum
	{
		public int Id { get; set; }

		public ParityColor Color { get; set; }
	}

	[DataRecord]
	public sealed class ParityBytes
	{
		public int Id { get; set; }

		public byte[]? Data { get; set; }
	}

	[DataRecord]
	public sealed class ParityDates
	{
		public int Id { get; set; }

		public DateOnly Day { get; set; }

		public TimeOnly Time { get; set; }

		public DateTimeOffset At { get; set; }
	}

	[DataRecord]
	public struct ParityPoint
	{
		public int X { get; set; }

		public int Y { get; set; }
	}

	[DataRecord]
	public sealed class NumericLine
	{
		public int Id { get; set; }

		public long Count { get; set; }

		public decimal Price { get; set; }
	}

	/// <summary>A record whose columns share a best common type still hands each value over as its own type.</summary>
	[Fact]
	public void GetValue_KeepsEachColumnsType()
	{
		var line = new NumericLine { Id = 1, Count = 2, Price = 3.5m };
		DataRecordMetadata<NumericLine> metadata = DataRecords.Get<NumericLine>();

		Assert.Equal([typeof(int), typeof(long), typeof(decimal)], Enumerable.Range(0, 3).Select(column => metadata.GetValue(line, column)!.GetType()));
	}

	[DataRecord]
	public sealed class ParityInit
	{
		public int Id { get; init; }

		public string Text { get; init; } = "";
	}

	public static TheoryData<string, string, object> Shapes => new()
	{
		{ "settable class", "SELECT 1 AS Id, 'a' AS Text", new ParityNote { Id = 1, Text = "a" } },
		{ "positional record", "SELECT 1 AS Id, 'a' AS Text", new ParityPair(1, "a") },
		{ "wider unresolvable constructor", "SELECT 1 AS Id, 'a' AS Text", new ParityWide(1, "a") },
		{ "absent column", "SELECT 1 AS Id", new ParityNote { Id = 1, Text = "" } },
		{ "extra column", "SELECT 1 AS Id, 'a' AS Text, 5 AS Extra", new ParityNote { Id = 1, Text = "a" } },
		{ "reordered columns", "SELECT 'a' AS Text, 1 AS Id", new ParityNote { Id = 1, Text = "a" } },
		{ "renamed column", "SELECT 1 AS Id, 'a' AS note_text", new ParityRenamed { Id = 1, Text = "a" } },
		{ "nullable null", "SELECT 1 AS Id, NULL AS Age", new ParityNullable { Id = 1, Age = null } },
		{ "enum as integer", "SELECT 1 AS Id, 2 AS Color", new ParityEnum { Id = 1, Color = ParityColor.Blue } },
		{ "enum as text", "SELECT 1 AS Id, 'Blue' AS Color", new ParityEnum { Id = 1, Color = ParityColor.Blue } },
		{ "byte array", "SELECT 1 AS Id, X'0102' AS Data", new ParityBytes { Id = 1, Data = [1, 2] } },
		{
			"date types",
			"SELECT 1 AS Id, '2024-01-02' AS Day, '10:30:00' AS Time, '2024-01-02 03:04:05+01:00' AS At",
			new ParityDates { Id = 1, Day = new DateOnly(2024, 1, 2), Time = new TimeOnly(10, 30), At = new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.FromHours(1)) }
		},
		{ "struct", "SELECT 3 AS X, 4 AS Y", new ParityPoint { X = 3, Y = 4 } },
		{ "init properties", "SELECT 1 AS Id, 'a' AS Text", new ParityInit { Id = 1, Text = "a" } },
		{ "null keeps the initializer", "SELECT 1 AS Id, NULL AS Text", new ParityNote { Id = 1, Text = "" } },
	};

	/// <summary>The expected values are those the reflection mapper returned for each shape (checked against it before it was removed).</summary>
	[Theory]
	[MemberData(nameof(Shapes))]
	public async Task GeneratedReader_MatchesReflectionMapper(string shape, string select, object expected)
	{
		Assert.NotNull(shape);
		object actual = await ReadAsync(expected.GetType(), select);

		Assert.Equivalent(expected, actual, strict: true);
	}

	[Fact]
	public async Task NullIntoANonNullableConstructorArgument_Throws()
	{
		InvalidCastException exception = await Assert.ThrowsAsync<InvalidCastException>(() => ReadAsync(typeof(ParityPair), "SELECT NULL AS Id, 'a' AS Text"));

		Assert.Equal(
			"Column 'Id' is NULL, but constructor parameter 'Id' of type 'System.Int32' cannot hold null. Declare the parameter nullable.",
			exception.Message);
	}

	private static async Task<object> ReadAsync(Type type, string select)
	{
		await using var connection = new SqliteConnection("Data Source=:memory:");
		await connection.OpenAsync();
		await using SqliteCommand command = connection.CreateCommand();
		command.CommandText = select;
		await using DbDataReader reader = await command.ExecuteReaderAsync();
		Assert.True(await reader.ReadAsync());

		DataRecordMetadata metadata = DataRecords.Get(type);
		return metadata.ReadObject(reader, DataRecordPlan.Create(metadata, reader));
	}
}
