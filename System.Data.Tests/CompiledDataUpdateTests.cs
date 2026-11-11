using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;
using System.Linq.Expressions;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>
/// Covers compiled updates: the UPDATE statement is produced once per builder, argument slots in the filter and in the
/// computed values become parameters that each Bind fills, everything else stays fixed, a bad update fails when it is
/// compiled, and the repository executes the cached statement.
/// </summary>
public sealed class CompiledDataUpdateTests
{
	private static readonly CompiledDataUpdate<CompiledProduct, int, decimal> Reprice =
		DataUpdater.Compile<CompiledProduct, int, decimal>(args => (
			DataQuery.For<CompiledProduct>().Where(p => p.CategoryId == args.Value1).Build(),
			DataUpdater.For<CompiledProduct>()
				.SetProperty(p => p.Price, p => p.Price * args.Value2)
				.SetProperty(p => p.Name, "repriced")));

	[Fact]
	public void Statement_IsBuiltOncePerBuilder_EachBindCarriesItsArguments()
	{
		var counting = new CountingUpdateBuilder();

		SqlQueryResult first = Reprice.Bind(1, 1.5m).BuildUpdate(counting);
		SqlQueryResult second = Reprice.Bind(2, 2m).BuildUpdate(counting);

		Assert.Equal(1, counting.UpdateBuilds);
		Assert.Equal(first.Sql, second.Sql);
		Assert.Equal([1.5m, "repriced", 1], Values(first));
		Assert.Equal([2m, "repriced", 2], Values(second));

		// Another builder (another dialect, other options) gets its own statement.
		var other = new CountingUpdateBuilder();
		_ = Reprice.Bind(3, 3m).BuildUpdate(other);
		Assert.Equal(1, other.UpdateBuilds);
		Assert.Equal(1, counting.UpdateBuilds);
	}

	[Fact]
	public void BoundStatement_HasNoPlaceholderLeft()
	{
		SqlQueryResult bound = Reprice.Bind(4, 1.1m).BuildUpdate(new MsDataSqlBuilder());

		Assert.All(bound.Parameters, parameter => Assert.False(parameter.IsArgument));
		Assert.Contains("[Price] = ([Price] * @", bound.Sql, StringComparison.Ordinal);
	}

	private static string s_label = "first";

	[Fact] // only argument slots vary: a value read inside a computed value is fixed when the statement is produced
	public void ValueOutsideTheSlots_IsFixedWhenTheStatementIsProduced()
	{
		CompiledDataUpdate<CompiledProduct, int> compiled = DataUpdater.Compile<CompiledProduct, int>(args => (
			DataQuery.For<CompiledProduct>().Where(p => p.Id == args.Value).Build(),
			DataUpdater.For<CompiledProduct>().SetProperty(p => p.Name, p => s_label)));
		var builder = new MsDataSqlBuilder();

		SqlQueryResult first = compiled.Bind(1).BuildUpdate(builder);
		s_label = "second";
		SqlQueryResult second = compiled.Bind(2).BuildUpdate(builder);

		Assert.Equal("first", Values(first)[0]);
		Assert.Equal("first", Values(second)[0]);
	}

	[Fact]
	public void Prepare_BuildsTheStatementNow()
	{
		CompiledDataUpdate<CompiledProduct, int> compiled = DataUpdater.Compile<CompiledProduct, int>(args => (
			DataQuery.For<CompiledProduct>().Where(p => p.Id == args.Value).Build(),
			DataUpdater.For<CompiledProduct>().SetProperty(p => p.IsActive, false)));
		var counting = new CountingUpdateBuilder();

		compiled.Prepare(counting);
		_ = compiled.Bind(7).BuildUpdate(counting);

		Assert.Equal(1, counting.UpdateBuilds);
	}

	[Fact] // the bound filter and the updater, which IDataRepository's default implementation hands to
	// UpdateAsync(query, updater), translate to the cached statement with the same values
	public void BoundQueryAndUpdater_TranslateToTheCachedStatement()
	{
		var builder = new MsDataSqlBuilder();
		BoundDataUpdate<CompiledProduct> bound = Reprice.Bind(5, 1.25m);

		SqlQueryResult cached = bound.BuildUpdate(builder);
		SqlQueryResult translated = Assert.IsAssignableFrom<IBoundDataQuery<CompiledProduct, CompiledProduct>>(bound.Query)
			.BuildUpdate(builder, bound.Updater);

		Assert.Equal(cached.Sql, translated.Sql);
		Assert.Equal(Values(cached), Values(translated));
	}

	[Fact] // a slot written to an enum stored as text binds as the column does, as a constant would
	public void EnumSlot_InAComputedValue_BindsLikeItsTextColumn()
	{
		CompiledDataUpdate<CompiledProduct, CompiledStatus> compiled = DataUpdater.Compile<CompiledProduct, CompiledStatus>(args => (
			DataQuery.For<CompiledProduct>().Where(p => p.IsActive).Build(),
			DataUpdater.For<CompiledProduct>().SetProperty(p => p.Status, p => args.Value)));
		var builder = new MsDataSqlBuilder();

		SqlQueryResult bound = compiled.Bind(CompiledStatus.Archived).BuildUpdate(builder);
		SqlQueryResult constant = builder.BuildUpdate(
			DataQuery.For<CompiledProduct>().Where(p => p.IsActive).Build(),
			DataUpdater.For<CompiledProduct>().SetProperty(p => p.Status, CompiledStatus.Archived));

		Assert.Equal(Values(constant), Values(bound));
		Assert.Contains("Archived", Values(bound));
	}

	[Fact] // the computed-value path of a plain update types an enum like its text column too
	public void ComputedEnumValue_OfAPlainUpdate_BindsLikeItsTextColumn()
	{
		SqlQueryResult update = new MsDataSqlBuilder().BuildUpdate(
			DataQuery.For<CompiledProduct>().Where(p => p.IsActive).Build(),
			DataUpdater.For<CompiledProduct>().SetProperty(p => p.Status, p => CompiledStatus.Archived));

		Assert.Contains("Archived", Values(update));
	}

	[Fact] // a data value slot written to its column binds as its primitive, as a constant would
	public void DataValueSlot_InAComputedValue_BindsAsItsPrimitive()
	{
		CompiledDataUpdate<Graded, int, Grade> compiled = DataUpdater.Compile<Graded, int, Grade>(args => (
			DataQuery.For<Graded>().Where(g => g.Id == args.Value1).Build(),
			DataUpdater.For<Graded>().SetProperty(g => g.Grade, g => args.Value2)));
		var builder = new MsDataSqlBuilder();

		SqlQueryResult bound = compiled.Bind(1, new Grade(7)).BuildUpdate(builder);
		SqlQueryResult constant = builder.BuildUpdate(
			DataQuery.For<Graded>().Where(g => g.Id == 1).Build(),
			DataUpdater.For<Graded>().SetProperty(g => g.Grade, new Grade(7)));

		Assert.Equal(Values(constant), Values(bound));
		Assert.Equal(7, Values(bound)[0]);
	}

	[Fact]
	public void CustomArgumentType_BindsPropertyByProperty()
	{
		CompiledDataUpdate<CompiledProduct, RepriceArgs> compiled = DataUpdater.Compile<CompiledProduct, RepriceArgs>(args => (
			DataQuery.For<CompiledProduct>().Where(p => p.CategoryId == args.CategoryId).Build(),
			DataUpdater.For<CompiledProduct>().SetProperty(p => p.Price, p => p.Price * args.Factor)));

		SqlQueryResult bound = compiled.Bind(new RepriceArgs(3, 0.9m)).BuildUpdate(new MsDataSqlBuilder());

		Assert.Equal([0.9m, 3], Values(bound));
	}

	[Fact] // nothing varies, so the statement is the same every time
	public void WithoutArguments_TheStatementIsCached()
	{
		CompiledDataUpdate<CompiledProduct> compiled = DataUpdater.Compile(() => (
			DataQuery.For<CompiledProduct>().Where(p => !p.IsActive).Build(),
			DataUpdater.For<CompiledProduct>().SetProperty(p => p.Price, 0m)));
		var counting = new CountingUpdateBuilder();

		_ = compiled.Bind().BuildUpdate(counting);
		_ = compiled.Bind().BuildUpdate(counting);

		Assert.Equal(1, counting.UpdateBuilds);
	}

	[Fact]
	public void Updater_IsAFrozenCopy()
	{
		DataUpdater<CompiledProduct> updater = DataUpdater.For<CompiledProduct>().SetProperty(p => p.IsActive, false);
		CompiledDataUpdate<CompiledProduct> compiled = DataUpdater.Compile(() => (DataQuery.For<CompiledProduct>().Build(), updater));

		// The caller's updater stays its own: a later change does not reach the compiled statement.
		_ = updater.SetProperty(p => p.Price, 1m);

		Assert.False(updater.IsFrozen);
		Assert.True(compiled.Updater.IsFrozen);
		Assert.Single(compiled.Updater.Updates);
		Assert.Throws<InvalidOperationException>(() => compiled.Updater.SetProperty(p => p.Name, "x"));
		Assert.Throws<InvalidOperationException>(() => compiled.Updater.SetProperty(p => p.Name, p => p.Name));
	}

	[Fact]
	public void Compile_AnUpdaterWithoutAPropertyUpdate_Throws() =>
		Assert.Throws<InvalidOperationException>(() =>
			DataUpdater.Compile(() => (DataQuery.For<CompiledProduct>().Build(), DataUpdater.For<CompiledProduct>())));

	[Fact] // an UPDATE cannot honour a row limit or an ordering: the update is refused when it is compiled
	public void Compile_AQueryThatIsNotAFilter_Throws() =>
		Assert.Throws<NotSupportedException>(() => DataUpdater.Compile<CompiledProduct, int>(args => (
			DataQuery.For<CompiledProduct>().OrderBy(p => p.Name).Take(args.Value).Build(),
			DataUpdater.For<CompiledProduct>().SetProperty(p => p.IsActive, false))));

	[Fact]
	public void Compile_AQueryWithACustomSource_Throws() =>
		Assert.Throws<InvalidOperationException>(() => DataUpdater.Compile(() => (
			DataQuery.For<CompiledProduct>(DataQuerySource.Raw($"SELECT * FROM Products")).Build(),
			DataUpdater.For<CompiledProduct>().SetProperty(p => p.IsActive, false))));

	[Fact]
	public void Compile_ANullFactory_Throws() =>
		Assert.Throws<ArgumentNullException>(() =>
			DataUpdater.Compile((Func<(DataQuery<CompiledProduct, CompiledProduct>, DataUpdater<CompiledProduct>)>)null!));

	[Fact]
	public async Task Repository_ExecutesTheCachedStatement_WithEachCallsArguments()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync(
			"CREATE TABLE Products (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Price NUMERIC NOT NULL, IsActive INTEGER NOT NULL, CategoryId INTEGER NOT NULL, ParentId INTEGER NULL, Status TEXT NOT NULL, Kind INTEGER NOT NULL)",
			"INSERT INTO Products VALUES (1, 'a', 10, 1, 1, NULL, 'Draft', 0), (2, 'b', 20, 1, 1, NULL, 'Draft', 0), (3, 'c', 30, 1, 2, NULL, 'Draft', 0)");
		var recorder = new Recorder();
		IDataRepository<CompiledProduct> repository = db.Repository<CompiledProduct>(recorder);

		int first = await repository.UpdateAsync(Reprice, 1, 2m);
		int second = await repository.UpdateAsync(Reprice, 2, 0.5m);

		Assert.Equal(2, first);
		Assert.Equal(1, second);
		Assert.Equal(2, recorder.Commands.Count);
		Assert.Equal(recorder.Commands[0], recorder.Commands[1]);
		Assert.Equal(20d, Convert.ToDouble(await db.ScalarAsync("SELECT Price FROM Products WHERE Id = 1")));
		Assert.Equal(40d, Convert.ToDouble(await db.ScalarAsync("SELECT Price FROM Products WHERE Id = 2")));
		Assert.Equal(15d, Convert.ToDouble(await db.ScalarAsync("SELECT Price FROM Products WHERE Id = 3")));
		Assert.Equal(3L, await db.ScalarAsync("SELECT COUNT(*) FROM Products WHERE Name = 'repriced'"));
	}

	[Fact] // every compiled-update arity has its extension, which binds the arguments in order
	public async Task Extensions_BindTheArgumentsInOrder()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync(
			"CREATE TABLE Products (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Price NUMERIC NOT NULL, IsActive INTEGER NOT NULL, CategoryId INTEGER NOT NULL, ParentId INTEGER NULL, Status TEXT NOT NULL, Kind INTEGER NOT NULL)",
			"INSERT INTO Products VALUES (1, 'a', 10, 1, 1, NULL, 'Draft', 0)");
		IDataRepository<CompiledProduct> repository = db.Repository<CompiledProduct>();
		CompiledDataUpdate<CompiledProduct, int, int, int, int, int, int, int, string> eight =
			DataUpdater.Compile<CompiledProduct, int, int, int, int, int, int, int, string>(args => (
				DataQuery.For<CompiledProduct>()
					.Where(p => p.Id == args.Value1 && p.CategoryId == args.Value2 && p.Id + args.Value3 + args.Value4 + args.Value5 + args.Value6 + args.Value7 > 0)
					.Build(),
				DataUpdater.For<CompiledProduct>().SetProperty(p => p.Name, p => args.Value8)));

		int changed = await repository.UpdateAsync(eight, 1, 1, 1, 1, 1, 1, 1, "eight");

		Assert.Equal(1, changed);
		Assert.Equal("eight", await db.ScalarAsync("SELECT Name FROM Products WHERE Id = 1"));
	}

	private const string ProductsDdl =
		"CREATE TABLE Products (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Price NUMERIC NOT NULL, IsActive INTEGER NOT NULL, CategoryId INTEGER NOT NULL, ParentId INTEGER NULL, Status TEXT NOT NULL, Kind INTEGER NOT NULL)";

	private const string ThreeProducts =
		"INSERT INTO Products VALUES (1, 'a', 10, 1, 1, NULL, 'Draft', 0), (2, 'b', 20, 1, 1, NULL, 'Draft', 0), (3, 'c', 30, 1, 2, NULL, 'Draft', 0)";

	[Fact] // one slot in the filter and in a value, another in a value only: each binds to its own place
	public async Task SlotsInTheFilterAndTheValues_BindEachWhereItIsRead()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync(ProductsDdl, ThreeProducts);
		CompiledDataUpdate<CompiledProduct, int, string, decimal> compiled =
			DataUpdater.Compile<CompiledProduct, int, string, decimal>(args => (
				DataQuery.For<CompiledProduct>().Where(p => p.Id >= args.Value1 && p.Price < args.Value3).Build(),
				DataUpdater.For<CompiledProduct>()
					.SetProperty(p => p.Name, p => args.Value2)
					.SetProperty(p => p.Price, p => args.Value3 * 2)));

		int changed = await db.Repository<CompiledProduct>().UpdateAsync(compiled, 2, "x", 25m);

		Assert.Equal(1, changed);
		Assert.Equal("x", await db.ScalarAsync("SELECT Name FROM Products WHERE Id = 2"));
		Assert.Equal(50d, Convert.ToDouble(await db.ScalarAsync("SELECT Price FROM Products WHERE Id = 2")));
		Assert.Equal(2L, await db.ScalarAsync("SELECT COUNT(*) FROM Products WHERE Name IN ('a', 'c')"));
	}

	[Fact] // a repository of your own gets IDataRepository's default: the bound filter and the updater, translated again
	public async Task DefaultImplementation_RunsTheUpdateThroughUpdateAsyncOfAQuery()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync(ProductsDdl, ThreeProducts);
		var repository = new ForwardingRepository(db.Repository<CompiledProduct>());

		int changed = await ((IDataRepository<CompiledProduct>)repository).UpdateAsync(Reprice.Bind(1, 3m));

		Assert.Equal(2, changed);
		Assert.Equal(1, repository.QueryUpdates);
		Assert.Equal(30d, Convert.ToDouble(await db.ScalarAsync("SELECT Price FROM Products WHERE Id = 1")));
		Assert.Equal(30d, Convert.ToDouble(await db.ScalarAsync("SELECT Price FROM Products WHERE Id = 3")));
	}

	[Fact]
	public async Task Repository_ANullUpdate_Throws()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync(ProductsDdl);

		await Assert.ThrowsAsync<ArgumentNullException>(() => db.Repository<CompiledProduct>().UpdateAsync((BoundDataUpdate<CompiledProduct>)null!));
		await Assert.ThrowsAsync<ArgumentNullException>(() => ((IDataRepository<CompiledProduct>)null!).UpdateAsync(Reprice, 1, 1m));
		await Assert.ThrowsAsync<ArgumentNullException>(() => db.Repository<CompiledProduct>().UpdateAsync((CompiledDataUpdate<CompiledProduct, int, decimal>)null!, 1, 1m));
	}

	[Fact] // a cancelled token stops the update before it reaches the table
	public async Task Repository_ACancelledToken_ChangesNothing()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync(ProductsDdl, ThreeProducts);

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
			db.Repository<CompiledProduct>().UpdateAsync(Reprice, 1, 2m, new CancellationToken(canceled: true)));

		Assert.Equal(10d, Convert.ToDouble(await db.ScalarAsync("SELECT Price FROM Products WHERE Id = 1")));
	}

	[Fact] // threads binding a cold update concurrently all get the same statement, with their own values
	public async Task ColdStatement_BoundConcurrently_IsTheSameForEveryThread()
	{
		CompiledDataUpdate<CompiledProduct, int> compiled = DataUpdater.Compile<CompiledProduct, int>(args => (
			DataQuery.For<CompiledProduct>().Where(p => p.Id == args.Value).Build(),
			DataUpdater.For<CompiledProduct>().SetProperty(p => p.IsActive, false)));
		var builder = new MsDataSqlBuilder();
		using var start = new Barrier(8);

		SqlQueryResult[] results = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() =>
		{
			start.SignalAndWait();
			return compiled.Bind(i).BuildUpdate(builder);
		})));

		Assert.Single(results.Select(result => result.Sql).Distinct());
		Assert.Equal(Enumerable.Range(0, 8).Cast<object?>(), results.Select(result => result.Parameters.Single(p => p.Value is int).Value));
	}

	private static object?[] Values(SqlQueryResult result) => [.. result.Parameters.Select(parameter => parameter.Value)];

	/// <summary>An IDataRepository of your own: only UpdateAsync of a query is implemented, the rest is not needed here.</summary>
	private sealed class ForwardingRepository(IDataRepository<CompiledProduct> inner) : IDataRepository<CompiledProduct>
	{
		public int QueryUpdates { get; private set; }

		public Task<int> UpdateAsync(IDataQuery<CompiledProduct, CompiledProduct> query, DataUpdater<CompiledProduct> updater, CancellationToken cancellationToken = default)
		{
			QueryUpdates++;
			return inner.UpdateAsync(query, updater, cancellationToken);
		}

		public IAsyncEnumerable<TResult> QueryAsync<TResult>(IDataQuery<CompiledProduct, TResult> query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public IAsyncPagedEnumerable<TResult> QueryPagedAsync<TResult>(IDataQuery<CompiledProduct, TResult> query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task<TResult> QuerySingleAsync<TResult>(IDataQuery<CompiledProduct, TResult> query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task<TResult?> QuerySingleOrDefaultAsync<TResult>(IDataQuery<CompiledProduct, TResult> query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task<TResult> QueryFirstAsync<TResult>(IDataQuery<CompiledProduct, TResult> query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task<TResult?> QueryFirstOrDefaultAsync<TResult>(IDataQuery<CompiledProduct, TResult> query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task<long> CountAsync<TResult>(IDataQuery<CompiledProduct, TResult> query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task<DataResults> QueryAsync(CancellationToken cancellationToken, params IDataQuery[] queries) => throw new NotSupportedException();
		public Task<bool> ExistsAsync<TResult>(IDataQuery<CompiledProduct, TResult> query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public IAsyncEnumerable<TResult> QueryRawAsync<TResult>(string sql, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public IAsyncEnumerable<TResult> QueryRawAsync<TResult>(string sql, Func<DbDataReader, TResult> mapper, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public IAsyncEnumerable<TResult> QueryRawAsync<TResult>(string sql, Linq.Expressions.Expression<Func<CompiledProduct, TResult>> selector, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public IAsyncEnumerable<TResult> QueryRawAsync<TResult>(DataCommand command, CancellationToken cancellationToken = default) => inner.QueryRawAsync<TResult>(command, cancellationToken);
		public IAsyncEnumerable<TResult> QueryRawAsync<TResult>(DataCommand command, Func<DbDataReader, TResult> mapper, CancellationToken cancellationToken = default) => inner.QueryRawAsync(command, mapper, cancellationToken);
		public Task<int> ExecuteAsync(string sql, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task<DataCommandResult> ExecuteAsync(DataCommand command, CancellationToken cancellationToken = default) => inner.ExecuteAsync(command, cancellationToken);
		public Task<DataResultSets> QueryMultipleAsync(DataCommand command, CancellationToken cancellationToken = default) => inner.QueryMultipleAsync(command, cancellationToken);
		public Task<DataCommandResult> ExecuteProcedureAsync(string name, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default) => inner.ExecuteProcedureAsync(name, parameters, cancellationToken);
		public Task<DataResultSets> QueryProcedureMultipleAsync(string name, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default) => inner.QueryProcedureMultipleAsync(name, parameters, cancellationToken);
		public IAsyncEnumerable<TResult> QueryProcedureAsync<TResult>(string name, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default) => inner.QueryProcedureAsync<TResult>(name, parameters, cancellationToken);
		public IAsyncEnumerable<TResult> QueryProcedureAsync<TResult>(string name, Func<DbDataReader, TResult> mapper, IEnumerable<SqlParameter>? parameters = null, CancellationToken cancellationToken = default) => inner.QueryProcedureAsync(name, mapper, parameters, cancellationToken);
		public Task<int> InsertAsync(CompiledProduct data, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task<int> InsertAsync(IEnumerable<CompiledProduct> data, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task<TIdentity> InsertAsync<TIdentity>(CompiledProduct data, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task<int> UpsertAsync(CompiledProduct data, Expression<Func<CompiledProduct, object?>>? conflictKey = null, CancellationToken cancellationToken = default) =>
			inner.UpsertAsync(data, conflictKey, cancellationToken);
		public Task<int> UpsertAsync(IEnumerable<CompiledProduct> data, Expression<Func<CompiledProduct, object?>>? conflictKey = null, CancellationToken cancellationToken = default) =>
			inner.UpsertAsync(data, conflictKey, cancellationToken);
		public Task<int> DeleteAsync(IDataQuery<CompiledProduct, CompiledProduct> query, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task UpdateAsync(CompiledProduct entity, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public Task DeleteAsync(CompiledProduct entity, CancellationToken cancellationToken = default) => throw new NotSupportedException();
		public void Dispose() { }
		public ValueTask DisposeAsync() => ValueTask.CompletedTask;
	}

	private sealed class Recorder : DataCommandInterceptor
	{
		public List<string> Commands { get; } = [];

		public override ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			Commands.Add(context.CommandText);
			return ValueTask.CompletedTask;
		}
	}

	private sealed class CountingUpdateBuilder : IDataSqlBuilder
	{
		private readonly MsDataSqlBuilder _inner = new();

		public int UpdateBuilds { get; private set; }

		public SqlDialect Dialect => _inner.Dialect;

		public SqlQueryResult BuildSelect<TEntity, TResult>(IDataQuery<TEntity, TResult> query) where TEntity : class => _inner.BuildSelect(query);

		public SqlQueryResult BuildCount<TEntity, TResult>(IDataQuery<TEntity, TResult> query) where TEntity : class => _inner.BuildCount(query);

		public SqlQueryResult BuildInsert<TEntity>(TEntity entity) where TEntity : class => _inner.BuildInsert(entity);

		public SqlQueryResult BuildInsertWithIdentity<TData, TIdentity>(TData data) where TData : class =>
			_inner.BuildInsertWithIdentity<TData, TIdentity>(data);

		public SqlQueryResult BuildInsertBatch<TEntity>(IEnumerable<TEntity> entities) where TEntity : class => _inner.BuildInsertBatch(entities);

		public SqlQueryResult BuildUpdate<TEntity>(IDataQuery<TEntity, TEntity> query, DataUpdater<TEntity> updater) where TEntity : class
		{
			UpdateBuilds++;
			return _inner.BuildUpdate(query, updater);
		}

		public SqlQueryResult BuildDelete<TEntity>(IDataQuery<TEntity, TEntity> query) where TEntity : class => _inner.BuildDelete(query);

		public SqlQueryResult BuildUpdateByKey<TEntity>(TEntity entity) where TEntity : class => _inner.BuildUpdateByKey(entity);

		public SqlQueryResult BuildDeleteByKey<TEntity>(TEntity entity) where TEntity : class => _inner.BuildDeleteByKey(entity);
	}
}

[DataQueryArgs]
public sealed partial record RepriceArgs(int CategoryId, decimal Factor);
