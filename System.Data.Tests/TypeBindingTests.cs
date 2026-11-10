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
		Assert.Equal(DbType.Date, Bound(new SqlParameter { Name = "p0", Type = typeof(DateOnly?), Value = null }, dialect).DbType);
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

		// No DbType names INTERVAL DAY TO SECOND: ODP.NET infers it from a TimeSpan whose DbType was never set 
		// default is 0).
		Assert.Equal(new TimeSpan(13, 45, 30), time.Value);
		Assert.False(((FakeDbParameter)time).DbTypeWasSet);
		Assert.Equal(TimeSpan.FromMinutes(90), span.Value);
		Assert.False(((FakeDbParameter)span).DbTypeWasSet);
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
	public void Oracle_NullDateOnly_IsADate()
	{
		Assert.Equal(DbType.Date, Bound(new SqlParameter { Name = "p0", Type = typeof(DateOnly?) }, SqlDialect.Oracle).DbType);
		Assert.Equal(DbType.Date, Bound(new SqlParameter { Name = "p0", Type = typeof(DateOnly) }, SqlDialect.Oracle).DbType);
	}

	[Theory]
	[InlineData(typeof(TimeSpan))]
	[InlineData(typeof(TimeSpan?))]
	[InlineData(typeof(TimeOnly))]
	[InlineData(typeof(TimeOnly?))]
	public void Oracle_NullInterval_LeavesTheDbTypeToTheProvider(Type type)
	{
		Assert.False(((FakeDbParameter)Bound(new SqlParameter { Name = "p0", Type = type }, SqlDialect.Oracle)).DbTypeWasSet);
		Assert.False(((FakeDbParameter)Bound(new SqlParameter { Name = "p0", Type = type, Value = null }, SqlDialect.Oracle)).DbTypeWasSet);
	}

	[Fact]
	public void SqlServer_StringSizeBoundaries()
	{
		static int Size(string text, DbType? dbType = null) =>
			Bound(new SqlParameter { Name = "p0", Value = text, DbType = dbType }, SqlDialect.SqlServer).Size;

		Assert.Equal(4000, Size(string.Empty));
		Assert.Equal(4000, Size(new string('x', 4000)));
		Assert.Equal(-1, Size(new string('x', 4001)));
		Assert.Equal(8000, Size(new string('x', 4001), DbType.AnsiString));
		Assert.Equal(8000, Size(new string('x', 8000), DbType.AnsiString));
		Assert.Equal(-1, Size(new string('x', 8001), DbType.AnsiString));
	}

	[Fact]
	public void EnumStoredAsVarchar_BindsAnsiStrings_ConstantAndSlot()
	{
		SqlQueryResult constant = new MsDataSqlBuilder().BuildSelect(
			DataQuery.For<CodedItem>().Where(item => item.Status == CodeStatus.Active && item.Wide == CodeStatus.Active).Build());
		Assert.Equal([DbType.AnsiString, null], constant.Parameters.Select(parameter => parameter.DbType));
		Assert.Equal("Active", constant.Parameters[0].Value);

		CompiledDataQuery<CodedItem, CodeStatus, CodedItem> compiled = DataQuery.Compile<CodedItem, CodeStatus, CodedItem>(args =>
			DataQuery.For<CodedItem>().Where(item => item.Status == args.Value).Build());
		SqlQueryResult slot = compiled.Bind(CodeStatus.Active).BuildSelect(new MsDataSqlBuilder());
		Assert.Equal(DbType.AnsiString, Assert.Single(slot.Parameters).DbType);
		Assert.Equal("Active", slot.Parameters[0].Value);
	}

	[Fact]
	public void StringMatchesAndMembershipOverAVarcharColumn_BindAnsiStrings()
	{
		foreach (SqlQueryResult result in new[]
		{
			new MsDataSqlBuilder().BuildSelect(DataQuery.For<CodedItem>().Where(item => item.Code.StartsWith("a")).Build()),
			new MsDataSqlBuilder().BuildSelect(DataQuery.For<CodedItem>().Where(item => item.Code.EndsWith("a")).Build()),
			new MsDataSqlBuilder().BuildSelect(DataQuery.For<CodedItem>().Where(item => item.Code.Contains("a")).Build()),
			new MsDataSqlBuilder().BuildSelect(DataQuery.For<CodedItem>().Where(item => new[] { "a", "b" }.Contains(item.Code)).Build()),
			new PostgreDataSqlBuilder().BuildSelect(DataQuery.For<CodedItem>().Where(item => item.Code.Contains("a")).Build()),
		})
		{
			Assert.NotEmpty(result.Parameters);
			Assert.All(result.Parameters, parameter => Assert.Equal(DbType.AnsiString, parameter.DbType));
		}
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

	[Column("Status", TypeName = "varchar(50)")]
	public CodeStatus Status { get; set; }

	[Column("Wide", TypeName = "nvarchar(50)")]
	public CodeStatus Wide { get; set; }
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

public enum CodeStatus
{
	None,
	Active,
}
