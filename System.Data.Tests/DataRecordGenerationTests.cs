using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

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
	public sealed class ParityInit
	{
		public int Id { get; init; }

		public string Text { get; init; } = "";
	}

	[Theory]
	[InlineData("settable class")]
	[InlineData("positional record")]
	[InlineData("wider unresolvable constructor")]
	[InlineData("absent column")]
	[InlineData("extra column")]
	[InlineData("reordered columns")]
	[InlineData("renamed column")]
	[InlineData("nullable null")]
	[InlineData("enum as integer")]
	[InlineData("enum as text")]
	[InlineData("byte array")]
	[InlineData("date types")]
	[InlineData("struct")]
	[InlineData("init properties")]
	[InlineData("null keeps the initializer")]
	[RequiresUnreferencedCode("Compares with the reflection mapper.")]
	[RequiresDynamicCode("Compares with the reflection mapper.")]
	public async Task GeneratedReader_MatchesReflectionMapper(string shape)
	{
		switch (shape)
		{
			case "settable class": await AssertParityAsync<ParityNote>("SELECT 1 AS Id, 'a' AS Text"); break;
			case "positional record": await AssertParityAsync<ParityPair>("SELECT 1 AS Id, 'a' AS Text"); break;
			case "wider unresolvable constructor": await AssertParityAsync<ParityWide>("SELECT 1 AS Id, 'a' AS Text"); break;
			case "absent column": await AssertParityAsync<ParityNote>("SELECT 1 AS Id"); break;
			case "extra column": await AssertParityAsync<ParityNote>("SELECT 1 AS Id, 'a' AS Text, 5 AS Extra"); break;
			case "reordered columns": await AssertParityAsync<ParityNote>("SELECT 'a' AS Text, 1 AS Id"); break;
			case "renamed column": await AssertParityAsync<ParityRenamed>("SELECT 1 AS Id, 'a' AS note_text"); break;
			case "nullable null": await AssertParityAsync<ParityNullable>("SELECT 1 AS Id, NULL AS Age"); break;
			case "enum as integer": await AssertParityAsync<ParityEnum>("SELECT 1 AS Id, 2 AS Color"); break;
			case "enum as text": await AssertParityAsync<ParityEnum>("SELECT 1 AS Id, 'Blue' AS Color"); break;
			case "byte array": await AssertParityAsync<ParityBytes>("SELECT 1 AS Id, X'0102' AS Data"); break;
			case "date types": await AssertParityAsync<ParityDates>("SELECT 1 AS Id, '2024-01-02' AS Day, '10:30:00' AS Time, '2024-01-02 03:04:05+01:00' AS At"); break;
			case "struct": await AssertParityAsync<ParityPoint>("SELECT 3 AS X, 4 AS Y"); break;
			case "init properties": await AssertParityAsync<ParityInit>("SELECT 1 AS Id, 'a' AS Text"); break;
			case "null keeps the initializer": await AssertParityAsync<ParityNote>("SELECT 1 AS Id, NULL AS Text"); break;
			default: throw new ArgumentOutOfRangeException(nameof(shape));
		}
	}

	[Fact]
	[RequiresUnreferencedCode("Compares with the reflection mapper.")]
	[RequiresDynamicCode("Compares with the reflection mapper.")]
	public async Task NullIntoANonNullableConstructorArgument_Throws()
	{
		await using var connection = new SqliteConnection("Data Source=:memory:");
		await connection.OpenAsync();
		await using SqliteCommand command = connection.CreateCommand();
		command.CommandText = "SELECT NULL AS Id, 'a' AS Text";
		await using DbDataReader reader = await command.ExecuteReaderAsync();
		Assert.True(await reader.ReadAsync());

		InvalidCastException expected = Assert.Throws<InvalidCastException>(() => new DataSqlMapper().MapToResult<ParityPair>(reader));
		DataRecordMetadata<ParityPair> metadata = DataRecords.Get<ParityPair>();
		InvalidCastException actual = Assert.Throws<InvalidCastException>(() => metadata.Read(reader, DataRecordPlan.Create(metadata, reader)));

		Assert.Equal(expected.Message, actual.Message);
	}

	[RequiresUnreferencedCode("Compares with the reflection mapper.")]
	[RequiresDynamicCode("Compares with the reflection mapper.")]
	private static async Task AssertParityAsync<T>(string select)
	{
		await using var connection = new SqliteConnection("Data Source=:memory:");
		await connection.OpenAsync();
		await using SqliteCommand command = connection.CreateCommand();
		command.CommandText = select;
		await using DbDataReader reader = await command.ExecuteReaderAsync();
		Assert.True(await reader.ReadAsync());

		T expected = new DataSqlMapper().MapToResult<T>(reader);
		DataRecordMetadata<T> metadata = DataRecords.Get<T>();
		T actual = metadata.Read(reader, DataRecordPlan.Create(metadata, reader));

		Assert.Equivalent(expected, actual, strict: true);
	}
}
