using System.Data.Common;

namespace System.Data.Tests;

/// <summary>The mapper reads records through their registered metadata, and only through it.</summary>
public sealed class DataSqlMapperMetadataTests
{
	public sealed class PlainResult
	{
		public int Id { get; set; }
	}

	[DataRecord]
	public sealed class ShapeRow
	{
		public int Id { get; set; }

		public string Text { get; set; } = "";
	}

	public sealed class SentinelRow
	{
		public string Text { get; set; } = "";
	}

	private sealed class SentinelMetadata() : DataRecordMetadata<SentinelRow>(
		"Sentinel",
		null,
		[new("Text", "Text", typeof(string), null, true, false, DataColumnGeneration.None, false, true)],
		[],
		hasParameterlessConstructor: true)
	{
		public override SentinelRow Read(DbDataReader reader, DataRecordPlan plan) => new() { Text = "sentinel" };

		public override object? GetValue(SentinelRow record, int column) => record.Text;

		public override void IncrementVersion(SentinelRow record)
		{
		}

		public override void SetValue(SentinelRow record, int column, object? value) => throw new NotSupportedException();
	}

	private static DbDataReader Reader(params (string Name, object Value)[] columns)
	{
		var table = new DataTable();
		foreach ((string name, object value) in columns)
		{
			table.Columns.Add(name, value.GetType());
		}

		table.Rows.Add([.. columns.Select(column => column.Value)]);
		DbDataReader reader = table.CreateDataReader();
		Assert.True(reader.Read());
		return reader;
	}

	[Fact]
	public void UnregisteredResult_ThrowsTheG1Message()
	{
		using DbDataReader reader = Reader(("Id", 1));

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => new DataSqlMapper().MapToResult<PlainResult>(reader));

		Assert.Equal(
			"'PlainResult' is not a data record: mark it [DataRecord] or add [assembly: DataRecord(typeof(PlainResult))].",
			exception.Message);
	}

	[Fact]
	public void PlanIsPerReaderShape()
	{
		var mapper = new DataSqlMapper();
		using DbDataReader first = Reader(("Id", 1), ("Text", "a"));
		using DbDataReader second = Reader(("Text", "b"), ("Id", 2));

		ShapeRow fromFirst = mapper.MapToResult<ShapeRow>(first);
		ShapeRow fromSecond = mapper.MapToResult<ShapeRow>(second);

		Assert.Equal((1, "a"), (fromFirst.Id, fromFirst.Text));
		Assert.Equal((2, "b"), (fromSecond.Id, fromSecond.Text));
	}

	[Fact]
	public void MapToResult_UsesTheRegisteredMetadata()
	{
		DataRecords.Register(new SentinelMetadata());
		using DbDataReader reader = Reader(("Text", "real"));

		Assert.Equal("sentinel", new DataSqlMapper().MapToResult<SentinelRow>(reader).Text);
	}
}
