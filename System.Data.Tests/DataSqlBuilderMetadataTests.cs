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
	}

	private sealed class CodeIdentityBuilder : DataSqlBuilderBase
	{
		public override SqlDialect Dialect => SqlDialect.SQLite;

		public override string ParameterPrefix => "@";

		protected override string LimitKeyword => "LIMIT";

		protected override bool LimitBeforeColumns => false;

		public override string QuoteIdentifier(string identifier) => $"\"{identifier}\"";

		protected override bool IsDatabaseGeneratedIdentity(DataColumnMetadata column) => column.PropertyName == "Code";

		protected override void AppendPaging(Text.StringBuilder sql, string? skip, string? take, bool hasOrderBy)
		{
		}
	}

	[Fact]
	public void IsDatabaseGeneratedIdentity_ReadsTheColumnMetadata()
	{
		SqlQueryResult insert = new CodeIdentityBuilder().BuildInsert(new Coded { Id = 1, Code = "x" });

		Assert.Contains("(\"Id\")", insert.Sql, StringComparison.Ordinal);
		Assert.DoesNotContain("\"Code\"", insert.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void TableName_ComesFromTheMetadata()
	{
		DataRecords.Register(new MetaTabledMetadata());

		Assert.Equal("\"s\".\"t_x\"", new LiteDataSqlBuilder().GetTableName<MetaTabled>());
	}
}
