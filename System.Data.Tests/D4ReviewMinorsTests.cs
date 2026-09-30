using System.Data.Common;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Data.Tests;

/// <summary>The minor findings of the System.Data D4 final review, each pinned by the scenario that exposed it.</summary>
public sealed class D4ReviewMinorsTests
{
	[Fact] // M-a: a custom dialect's savepoint limit, given to the scope directly
	public void CustomDialect_SavepointLimit_IsHonouredByTheScope()
	{
		using var scope = new DataConnectionScope(new SqliteConnection("Data Source=:memory:"), new ShortSavepoints());
		using IDataTransaction transaction = scope.BeginTransaction();

		Assert.Throws<ArgumentException>(() => scope.BeginSavepoint("abcdef"));
		using IDataTransaction accepted = scope.BeginSavepoint("abcde");
	}

	[Fact] // M-a: and through DataBuilder.UseSqlDialect
	public void CustomDialect_SavepointLimit_ReachesTheScope_ThroughDataBuilder()
	{
		var services = new ServiceCollection();
		services.AddXData(data => data
			.UseDataSource(SqliteFactory.Instance.CreateDataSource("Data Source=:memory:"), SqlDialect.SQLite)
			.UseSqlDialect(new ShortSavepoints()));
		using ServiceProvider provider = services.BuildServiceProvider();
		using IServiceScope serviceScope = provider.CreateScope();
		IDataConnectionScope scope = serviceScope.ServiceProvider.GetRequiredService<IDataConnectionScope>();
		using IDataTransaction transaction = scope.BeginTransaction();

		Assert.Throws<ArgumentException>(() => scope.BeginSavepoint("abcdef"));
	}

	[Fact] // M-c: a reader failing while it closes fails the command
	public async Task Reader_FailingWhileItCloses_ReportsTheFailure()
	{
		var connection = new FakeRepoConnection();
		var table = new DataTable();
		table.Columns.Add("Id", typeof(int));
		table.Columns.Add("Name", typeof(string));
		table.Rows.Add(1, "a");
		connection.SetNextReader(new ThrowingOnCloseReader(table.CreateDataReader()));
		var interceptor = new CountingInterceptor();
		var repository = new DataRepository<RepoEntity>(
			new DataConnectionScope(connection, SqlDialect.SqlServer),
			new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper()),
			interceptor);

		await Assert.ThrowsAsync<InvalidOperationException>(async () =>
		{
			await foreach (RepoEntity _ in repository.QueryAsync(DataQuery.For<RepoEntity>().Build()))
			{
			}
		});

		Assert.Equal(1, interceptor.Failed);
		Assert.Equal(0, interceptor.Executed);
	}

	[Theory] // M-e: DateOnly and TimeOnly sets, as table-valued and array parameters
	[InlineData(SqlParameterKind.TableValued)]
	[InlineData(SqlParameterKind.Array)]
	public void DateOnlyAndTimeOnly_Sets_Bind(SqlParameterKind kind)
	{
		foreach ((object value, Type type) in new (object, Type)[] { (new DateOnly(2024, 1, 2), typeof(DateOnly)), (new TimeOnly(10, 30), typeof(TimeOnly)) })
		{
			using var command = new FakeDbCommand();
			var parameter = new SqlParameter
			{
				Name = "p0",
				Kind = kind,
				TypeName = "dbo.Values",
				ElementType = type,
				Values = [value],
				ConfigureTableValued = static (_, _) => { },
			};

			new SqlQueryResult("SELECT 1", [parameter]).ApplyParameters(command, kind == SqlParameterKind.Array ? SqlDialect.PostgreSql : SqlDialect.SqlServer);

			object bound = command.Parameters[0].Value!;
			if (kind == SqlParameterKind.TableValued)
			{
				Assert.Equal(type, Assert.IsType<DataTable>(bound).Columns[0].DataType);
			}
			else
			{
				Assert.Equal(type, bound.GetType().GetElementType());
			}
		}
	}

	[Fact] // M-f: an explicit InTable needs the binder; the option that turns the threshold path off does not help it
	public void MissingBinder_Message_FitsTheCase()
	{
		int[] ids = [1, 2, 3];
		NotSupportedException inTable = Assert.Throws<NotSupportedException>(() => new MsDataSqlBuilder()
			.BuildSelect(DataQuery.For<PredicateEntity>().Where(e => SqlFunctions.InTable(e.Id, ids, "dbo.IntList")).Build()));
		var options = new DataSqlBuilderOptions { CollectionParameterThreshold = 2 };
		options.TableTypeNames[typeof(int)] = "dbo.IntList";
		NotSupportedException threshold = Assert.Throws<NotSupportedException>(() => new MsDataSqlBuilder(options)
			.BuildSelect(DataQuery.For<PredicateEntity>().Where(e => ids.Contains(e.Id)).Build()));

		Assert.DoesNotContain(nameof(DataSqlBuilderOptions.UseCollectionParameters), inTable.Message, StringComparison.Ordinal);
		Assert.Contains(nameof(DataSqlBuilderOptions.UseCollectionParameters), threshold.Message, StringComparison.Ordinal);
		Assert.Contains(nameof(DataSqlBuilderOptions.ConfigureTableValuedParameter), threshold.Message, StringComparison.Ordinal);
	}

	[Fact] // Oracle container: ODP.NET has no Guid; RAW(16) holds Guid.ToByteArray(), which the reader turns back
	public void Oracle_Guid_BindsAsItsBytes()
	{
		Guid token = Guid.Parse("8c4d7f6e-1f2a-4b3c-9d8e-7f6a5b4c3d2e");
		using var command = new FakeDbCommand();

		new SqlQueryResult("SELECT 1", [new SqlParameter { Name = "p0", Value = token }]).ApplyParameters(command, SqlDialect.Oracle);

		Assert.Equal(token.ToByteArray(), Assert.IsType<byte[]>(command.Parameters[0].Value));
		Assert.Equal(DbType.Binary, command.Parameters[0].DbType);
	}

	[Fact] // M-g: an explicit table source follows the dialect's schema rule
	public void TableSource_OnSqlite_IsBare()
	{
		string lite = new LiteDataSqlBuilder().BuildSelect(DataQuery.For<SourceProduct>(DataQuerySource.Table("vw_Active", schema: "reporting")).Build()).Sql;
		string ms = new MsDataSqlBuilder().BuildSelect(DataQuery.For<SourceProduct>(DataQuerySource.Table("vw_Active", schema: "reporting")).Build()).Sql;

		Assert.DoesNotContain("reporting", lite, StringComparison.Ordinal);
		Assert.Contains("[reporting].[vw_Active]", ms, StringComparison.Ordinal);
	}

	[Fact] // M-h: the chain's telemetry survives any registration in between
	public void FlatInterceptor_AfterAnotherDirectRegistration_KeepsTheTelemetryOptions()
	{
		var services = new ServiceCollection();
		services.AddXData(data => data
			.UseDataSource(SqliteFactory.Instance.CreateDataSource("Data Source=:memory:"), SqlDialect.SQLite)
			.AddInterceptor<CountingInterceptor>()
			.ConfigureTelemetry(options => options.RecordCommandText = true));
		services.AddSingleton<IDataCommandInterceptor>(new CountingInterceptor());
		services.AddXDataCommandInterceptor<SecondCounting>();
		using ServiceProvider provider = services.BuildServiceProvider();

		var chain = Assert.IsType<DataCommandInterceptorChain>(provider.GetRequiredService<IDataCommandInterceptor>());
		Assert.True(chain.Telemetry.RecordCommandText);
	}

	[Fact] // M-i: a paging slot is a literal fragment declared outside it; a dialect writing it twice still repeats nothing
	public void Oracle_PagingSlotWrittenTwice_GetsItsOwnParameter()
	{
		CompiledDataQuery<SourceProduct, int, SourceProduct> compiled = DataQuery.Compile<SourceProduct, int, SourceProduct>(args =>
			DataQuery.For<SourceProduct>().OrderBy(p => p.Id).Skip(0).Take(args.Value).Build());

		SqlQueryResult result = compiled.Bind(5).BuildSelect(new DataSqlBuilder(new RepeatingPaging()));

		string[] placeholders = [.. System.Text.RegularExpressions.Regex.Matches(result.Sql, @":p\d+\b").Select(match => match.Value)];
		Assert.Equal(placeholders.Length, placeholders.Distinct().Count());
		Assert.Equal(placeholders.Length, result.Parameters.Count);
	}

	/// <summary>Writes the row limit twice, as a custom paging hook may.</summary>
	private sealed class RepeatingPaging : OracleDialect
	{
		public override void WritePaging(SqlWriter writer, SqlFragment? skip, SqlFragment? take, bool hasOrderBy)
		{
			base.WritePaging(writer, skip, take, hasOrderBy);
			if (take is { } limit)
			{
				_ = writer.Write(" -- ").Write(limit).Write(" ").Write(limit);
			}
		}
	}

	private sealed class ShortSavepoints : SqliteDialect
	{
		public override int MaxSavepointNameLength => 5;
	}

	private class CountingInterceptor : DataCommandInterceptor
	{
		private int _executed;
		private int _failed;

		public int Executed => Volatile.Read(ref _executed);

		public int Failed => Volatile.Read(ref _failed);

		public override ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default)
		{
			_ = Interlocked.Increment(ref _executed);
			return ValueTask.CompletedTask;
		}

		public override ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default)
		{
			_ = Interlocked.Increment(ref _failed);
			return ValueTask.CompletedTask;
		}
	}

	private sealed class SecondCounting : CountingInterceptor;

	/// <summary>A reader whose close fails, as a provider surfacing an error of a trailing statement does.</summary>
	private sealed class ThrowingOnCloseReader(DbDataReader inner) : DbDataReader
	{
		public override int Depth => inner.Depth;
		public override int FieldCount => inner.FieldCount;
		public override bool HasRows => inner.HasRows;
		public override bool IsClosed => inner.IsClosed;
		public override int RecordsAffected => inner.RecordsAffected;
		public override object this[int ordinal] => inner[ordinal];
		public override object this[string name] => inner[name];
		public override bool GetBoolean(int ordinal) => inner.GetBoolean(ordinal);
		public override byte GetByte(int ordinal) => inner.GetByte(ordinal);
		public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => inner.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);
		public override char GetChar(int ordinal) => inner.GetChar(ordinal);
		public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => inner.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);
		public override string GetDataTypeName(int ordinal) => inner.GetDataTypeName(ordinal);
		public override DateTime GetDateTime(int ordinal) => inner.GetDateTime(ordinal);
		public override decimal GetDecimal(int ordinal) => inner.GetDecimal(ordinal);
		public override double GetDouble(int ordinal) => inner.GetDouble(ordinal);
		public override System.Collections.IEnumerator GetEnumerator() => inner.GetEnumerator();
		public override Type GetFieldType(int ordinal) => inner.GetFieldType(ordinal);
		public override float GetFloat(int ordinal) => inner.GetFloat(ordinal);
		public override Guid GetGuid(int ordinal) => inner.GetGuid(ordinal);
		public override short GetInt16(int ordinal) => inner.GetInt16(ordinal);
		public override int GetInt32(int ordinal) => inner.GetInt32(ordinal);
		public override long GetInt64(int ordinal) => inner.GetInt64(ordinal);
		public override string GetName(int ordinal) => inner.GetName(ordinal);
		public override int GetOrdinal(string name) => inner.GetOrdinal(name);
		public override string GetString(int ordinal) => inner.GetString(ordinal);
		public override object GetValue(int ordinal) => inner.GetValue(ordinal);
		public override int GetValues(object[] values) => inner.GetValues(values);
		public override bool IsDBNull(int ordinal) => inner.IsDBNull(ordinal);
		public override bool NextResult() => inner.NextResult();
		public override bool Read() => inner.Read();
		public override ValueTask DisposeAsync() => throw new InvalidOperationException("close failed");
	}
}
