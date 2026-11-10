using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;
using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>E2: DateOnly and TimeOnly typed in every dialect, single-byte strings, SQL Server string sizes.</summary>
public sealed class TypeBindingTests
{
	private static DbParameter Bound(SqlParameter parameter, SqlDialect dialect)
	{
		using var command = new FakeDbCommand();
		new SqlQueryResult("SELECT 1", [parameter]).ApplyParameters(command, dialect);
		return command.Parameters[0];
	}

	[Theory]
	[InlineData(SqlDialect.SqlServer)]
	[InlineData(SqlDialect.PostgreSql)]
	[InlineData(SqlDialect.MySql)]
	[InlineData(SqlDialect.SQLite)]
	public void DateOnly_IsADate_AndTimeOnly_ATime(SqlDialect dialect)
	{
		Assert.Equal(DbType.Date, Bound(new SqlParameter { Name = "p0", Value = new DateOnly(2026, 11, 10) }, dialect).DbType);
		Assert.Equal(DbType.Time, Bound(new SqlParameter { Name = "p0", Value = new TimeOnly(13, 45) }, dialect).DbType);
		Assert.Equal(DbType.Date, Bound(new SqlParameter { Name = "p0", Type = typeof(DateOnly?) }, dialect).DbType);
	}

	[Fact]
	public void Oracle_DateOnly_IsTheDateAtMidnight()
	{
		DbParameter parameter = Bound(new SqlParameter { Name = "p0", Value = new DateOnly(2026, 11, 10) }, SqlDialect.Oracle);

		Assert.Equal(new DateTime(2026, 11, 10), parameter.Value);
		Assert.Equal(DbType.Date, parameter.DbType);
	}

	[Fact]
	public void Oracle_TimeOnlyAndTimeSpan_AreIntervals_TypedByTheProvider()
	{
		DbParameter time = Bound(new SqlParameter { Name = "p0", Value = new TimeOnly(13, 45, 30) }, SqlDialect.Oracle);
		DbParameter span = Bound(new SqlParameter { Name = "p0", Value = TimeSpan.FromMinutes(90) }, SqlDialect.Oracle);

		// No DbType names INTERVAL DAY TO SECOND: ODP.NET infers it from a TimeSpan whose DbType was never set (the fake's
		// default is 0).
		Assert.Equal(new TimeSpan(13, 45, 30), time.Value);
		Assert.Equal(default, time.DbType);
		Assert.Equal(TimeSpan.FromMinutes(90), span.Value);
		Assert.Equal(default, span.DbType);
	}

	[Fact]
	public void ExplicitDbType_WinsOverTheType() =>
		Assert.Equal(DbType.AnsiString, Bound(new SqlParameter { Name = "p0", Value = "a", Type = typeof(string), DbType = DbType.AnsiString }, SqlDialect.PostgreSql).DbType);

	[Fact]
	public void SingleByteColumns_BindAnsiStrings()
	{
		SqlQueryResult result = new MsDataSqlBuilder().BuildSelect(
			DataQuery.For<CodedItem>().Where(item => item.Code == "a" && item.Plain == "b" && item.Name == "c").Build());

		Assert.Equal([DbType.AnsiString, DbType.AnsiString, null], result.Parameters.Select(parameter => parameter.DbType));
		Assert.False(DataRecords.Get<CodedItem>().Columns.Single(column => column.PropertyName == nameof(CodedItem.Plain)).IsUnicode);
		Assert.True(DataRecords.Get<CodedItem>().Columns.Single(column => column.PropertyName == nameof(CodedItem.Name)).IsUnicode);
	}

	[Fact]
	public void SqlServer_StringSizes_AreStable()
	{
		Assert.Equal(4000, Bound(new SqlParameter { Name = "p0", Value = "abc" }, SqlDialect.SqlServer).Size);
		Assert.Equal(8000, Bound(new SqlParameter { Name = "p0", Value = "abc", DbType = DbType.AnsiString }, SqlDialect.SqlServer).Size);
		Assert.Equal(-1, Bound(new SqlParameter { Name = "p0", Value = new string('x', 4001) }, SqlDialect.SqlServer).Size);
		Assert.Equal(12, Bound(new SqlParameter { Name = "p0", Value = "abc", Size = 12 }, SqlDialect.SqlServer).Size);
		Assert.Equal(0, Bound(new SqlParameter { Name = "p0", Value = "abc" }, SqlDialect.PostgreSql).Size);
	}

	[Fact]
	public async Task Sqlite_DateOnlyAndTimeOnly_RoundTrip_AndFilter()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Slots (Id INTEGER PRIMARY KEY, Day TEXT NOT NULL, At TEXT NOT NULL, Until TEXT NULL)");
		DataRepository<TypedSlot> slots = db.Repository<TypedSlot>();
		var day = new DateOnly(2026, 11, 10);
		var at = new TimeOnly(13, 45, 30, 125);
		await slots.InsertAsync(new TypedSlot { Id = 1, Day = day, At = at });
		await slots.InsertAsync(new TypedSlot { Id = 2, Day = day.AddDays(1), At = at, Until = day });

		TypedSlot read = await slots.QuerySingleAsync(DataQuery.For<TypedSlot>().Where(slot => slot.Day == day).Build());

		Assert.Equal((1, day, at, (DateOnly?)null), (read.Id, read.Day, read.At, read.Until));
		Assert.Equal(2, (await slots.QuerySingleAsync(DataQuery.For<TypedSlot>().Where(slot => slot.Until == day).Build())).Id);
	}
}

[Table("Codes")]
[DataRecord]
public sealed class CodedItem
{
	[Key]
	public int Id { get; set; }

	[Column(TypeName = "varchar(20)")]
	public string Code { get; set; } = "";

	[Microsoft.EntityFrameworkCore.Unicode(false)]
	public string Plain { get; set; } = "";

	public string Name { get; set; } = "";
}

[Table("Slots")]
[DataRecord]
public sealed class TypedSlot
{
	[Key]
	public int Id { get; set; }

	public DateOnly Day { get; set; }

	public TimeOnly At { get; set; }

	public DateOnly? Until { get; set; }
}
