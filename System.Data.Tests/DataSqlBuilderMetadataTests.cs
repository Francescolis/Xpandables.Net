using System.Data.Common;

namespace System.Data.Tests;

/// <summary>The SQL builder takes tables, columns and generated columns from the records' metadata.</summary>
public sealed class DataSqlBuilderMetadataTests
{
	[DataRecord]
	public sealed class Coded
	{
		public int Id { get; set; }

		public string Code { get; set; } = "";
	}

	public sealed class MetaTabled
	{
		public int Id { get; set; }
	}

	private sealed class MetaTabledMetadata() : DataRecordMetadata<MetaTabled>(
		"t_x",
		"s",
		[new("Id", "Id", typeof(int), null, false, true, DataColumnGeneration.None, false, true)],
		[],
		hasParameterlessConstructor: true)
	{
		public override MetaTabled Read(DbDataReader reader, DataRecordPlan plan) => throw new NotSupportedException();

		public override object? GetValue(MetaTabled record, int column) => record.Id;

		public override void IncrementVersion(MetaTabled record)
		{
		}

		public override void SetValue(MetaTabled record, int column, object? value) => throw new NotSupportedException();
	}

	[Fact]
	public void TableName_ComesFromTheMetadata()
	{
		DataRecords.Register(new MetaTabledMetadata());

		Assert.Equal("\"s\".\"t_x\"", new PostgreDataSqlBuilder().GetTableName<MetaTabled>());
	}
}
