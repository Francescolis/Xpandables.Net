using System.Data.Common;

using Microsoft.Data.Sqlite;

namespace System.Data.Tests;

/// <summary>The data record metadata API: the registry, the per-reader plan and the object forms.</summary>
public sealed class DataRecordMetadataTests
{
	public sealed class MetaNote
	{
		public int Id { get; set; }

		public string Text { get; set; } = "";
	}

	public sealed class MetaPair(int id, string text)
	{
		public int Id { get; } = id;

		public string Text { get; } = text;
	}

	public struct MetaPoint
	{
		public int X { get; set; }
	}

	public sealed class Registered1;

	public sealed class Unregistered1;

	private static DataColumnMetadata Column(string property, string? column = null, bool canWrite = true, bool isKey = false) =>
		new(property, column ?? property, typeof(object), null, true, isKey, DataColumnGeneration.None, false, canWrite);

	private sealed class TestMetadata<T>(
		IReadOnlyList<DataColumnMetadata> columns,
		IReadOnlyList<DataConstructorMetadata>? constructors = null,
		bool parameterless = true,
		string table = "T") : DataRecordMetadata<T>(table, null, columns, constructors ?? [], parameterless)
	{
		public override T Read(DbDataReader reader, DataRecordPlan plan) => throw new NotSupportedException();

		public override object? GetValue(T record, int column) => throw new NotSupportedException();

		public override void IncrementVersion(T record)
		{
		}

		public override void SetValue(T record, int column, object? value) => throw new NotSupportedException();
	}

	private static async Task<(SqliteConnection Connection, DbDataReader Reader)> ReadAsync(string select)
	{
		var connection = new SqliteConnection("Data Source=:memory:");
		await connection.OpenAsync();
		SqliteCommand command = connection.CreateCommand();
		command.CommandText = select;
		DbDataReader reader = await command.ExecuteReaderAsync();
		Assert.True(await reader.ReadAsync());
		return (connection, reader);
	}

	[Fact]
	public void Get_Unregistered_ThrowsTheG1Message()
	{
		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => DataRecords.Get<Unregistered1>());

		Assert.Equal(
			"'Unregistered1' is not a data record: mark it [DataRecord] or add [assembly: DataRecord(typeof(Unregistered1))].",
			exception.Message);
	}

	[Fact]
	public void Register_Twice_KeepsTheFirst()
	{
		var first = new TestMetadata<Registered1>([Column("A")], table: "first");
		DataRecords.Register(first);
		DataRecords.Register(new TestMetadata<Registered1>([Column("A")], table: "second"));

		Assert.Same(first, DataRecords.Get<Registered1>());
		Assert.Same(first, DataRecords.Get(typeof(Registered1)));
	}

	[Fact]
	public async Task Plan_BindsColumnsByColumnNameThenPropertyName()
	{
		(SqliteConnection connection, DbDataReader reader) = await ReadAsync("SELECT 'a' AS Text, 1 AS note_id");
		await using (connection)
		await using (reader)
		{
			DataRecordPlan plan = DataRecordPlan.Create(new TestMetadata<MetaNote>([Column("Id", "note_id"), Column("Text")]), reader);

			Assert.Equal(-1, plan.Constructor);
			Assert.Equal([1, 0], plan.ColumnOrdinals.ToArray());
		}
	}

	[Fact]
	public async Task Plan_AbsentColumn_IsMinusOne()
	{
		(SqliteConnection connection, DbDataReader reader) = await ReadAsync("SELECT 1 AS Id");
		await using (connection)
		await using (reader)
		{
			DataRecordPlan plan = DataRecordPlan.Create(new TestMetadata<MetaNote>([Column("Id"), Column("Text")]), reader);

			Assert.Equal([0, -1], plan.ColumnOrdinals.ToArray());
		}
	}

	[Fact]
	public async Task Plan_PrefersParameterlessConstructor()
	{
		(SqliteConnection connection, DbDataReader reader) = await ReadAsync("SELECT 1 AS Id, 'a' AS Text");
		await using (connection)
		await using (reader)
		{
			var metadata = new TestMetadata<MetaNote>([Column("Id"), Column("Text")], [new(["id", "text"], [0, 1])], parameterless: true);

			Assert.Equal(-1, DataRecordPlan.Create(metadata, reader).Constructor);
		}
	}

	[Fact]
	public async Task Plan_PicksTheWidestResolvableConstructor()
	{
		(SqliteConnection connection, DbDataReader reader) = await ReadAsync("SELECT 'a' AS Text, 7 AS Id");
		await using (connection)
		await using (reader)
		{
			var metadata = new TestMetadata<MetaPair>(
				[Column("Id", canWrite: false), Column("Text", canWrite: false)],
				[new(["id", "text", "extra"], [0, 1, -1]), new(["id", "text"], [0, 1]), new(["id"], [0])],
				parameterless: false);

			DataRecordPlan plan = DataRecordPlan.Create(metadata, reader);

			Assert.Equal(1, plan.Constructor);
			Assert.Equal([1, 0], plan.ArgumentOrdinals.ToArray());
			Assert.Equal([-1, -1], plan.ColumnOrdinals.ToArray());
		}
	}

	[Fact]
	public async Task Plan_ConstructorParameterFallsBackToAColumnNamedLikeIt()
	{
		(SqliteConnection connection, DbDataReader reader) = await ReadAsync("SELECT 7 AS code");
		await using (connection)
		await using (reader)
		{
			var metadata = new TestMetadata<MetaPair>([Column("Id", canWrite: false)], [new(["code"], [-1])], parameterless: false);

			Assert.Equal([0], DataRecordPlan.Create(metadata, reader).ArgumentOrdinals.ToArray());
		}
	}

	[Fact]
	public async Task Plan_NoResolvableConstructor_Throws()
	{
		(SqliteConnection connection, DbDataReader reader) = await ReadAsync("SELECT 1 AS Other");
		await using (connection)
		await using (reader)
		{
			var metadata = new TestMetadata<MetaPair>([Column("Id", canWrite: false)], [new(["id"], [0])], parameterless: false);

			InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => DataRecordPlan.Create(metadata, reader));
			Assert.StartsWith("No suitable public constructor was found for", exception.Message, StringComparison.Ordinal);
		}
	}

	[Fact]
	public async Task Plan_NothingBound_Throws()
	{
		(SqliteConnection connection, DbDataReader reader) = await ReadAsync("SELECT 1 AS Other");
		await using (connection)
		await using (reader)
		{
			InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
				() => DataRecordPlan.Create(new TestMetadata<MetaNote>([Column("Id"), Column("Text")]), reader));
			Assert.StartsWith("No column of the result set maps to a writable property of", exception.Message, StringComparison.Ordinal);
		}
	}

	[Fact]
	public async Task Plan_Range_OnlySeesItsColumns()
	{
		(SqliteConnection connection, DbDataReader reader) = await ReadAsync("SELECT 1 AS Id, 'x' AS Text, 2 AS Id, 'y' AS Text");
		await using (connection)
		await using (reader)
		{
			DataRecordPlan plan = DataRecordPlan.Create(new TestMetadata<MetaNote>([Column("Id"), Column("Text")]), reader, start: 2, end: 4);

			Assert.Equal([2, 3], plan.ColumnOrdinals.ToArray());
		}
	}

	[Fact]
	public void Keys_AreTheKeyColumnsInOrder()
	{
		var metadata = new TestMetadata<MetaNote>([Column("B", isKey: true), Column("Text"), Column("A", isKey: true)]);

		Assert.Equal(["B", "A"], metadata.Keys.Select(key => key.PropertyName));
	}

	[Fact]
	public void ValueType_IncrementVersionObject_Throws()
	{
		var metadata = new TestMetadata<MetaPoint>([Column("X")]);

		Assert.Throws<NotSupportedException>(() => metadata.IncrementVersionObject(new MetaPoint()));
	}

	[Fact]
	public async Task RecordValue_ReadsWithTheConversionRules()
	{
		(SqliteConnection connection, DbDataReader reader) = await ReadAsync("SELECT 5 AS N, NULL AS Missing");
		await using (connection)
		await using (reader)
		{
			Assert.Equal(5, DataRecordValue.Read<int>(reader, 0));
			Assert.Null(DataRecordValue.Read<int?>(reader, 1));
			Assert.Equal(5m, DataRecordValue.ReadObject(reader, 0, typeof(decimal)));
		}
	}

	[DataRecord]
	public sealed class Numbered
	{
		[System.ComponentModel.DataAnnotations.Key]
		[System.ComponentModel.DataAnnotations.Schema.DatabaseGenerated(System.ComponentModel.DataAnnotations.Schema.DatabaseGeneratedOption.Identity)]
		public long Id { get; set; }

		public string Name { get; set; } = "";
	}

	[Fact]
	public void SetValue_ConvertsAndAssigns()
	{
		var numbered = new Numbered();

		DataRecords.Get<Numbered>().SetValue(numbered, 0, 5);
		Assert.Equal(5L, numbered.Id);

		DataRecords.Get(typeof(Numbered)).SetValueObject(numbered, 0, 6);
		Assert.Equal(6L, numbered.Id);
	}
}
