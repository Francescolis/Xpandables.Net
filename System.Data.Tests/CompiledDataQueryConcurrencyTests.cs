namespace System.Data.Tests;

/// <summary>
/// A compiled query is normally held in a <see langword="static readonly"/> field and executed by
/// every request thread, so the statements it caches per builder are read concurrently while they
/// are still being published. These tests race many threads on cold plans and require every
/// reader to see a complete statement.
/// </summary>
public sealed class CompiledDataQueryConcurrencyTests
{
	private const int Iterations = 4_000;

	[Fact]
	public void Cold_Plan_Should_Never_Expose_A_Partially_Published_Statement()
	{
		// The builder answers instantly, so every thread reaches the publication of the cached
		// statement at the same moment: the window in which a torn read can happen.
		var builder = new InstantSqlBuilder(new SqlQueryResult(
			"SELECT 1 WHERE [CategoryId] = @p0",
			[new SqlParameter { Name = "p0", Type = typeof(int), ArgumentIndex = 0 }]));

		int threads = Math.Clamp(Environment.ProcessorCount, 4, 16);
		int failures = 0;

		for (int iteration = 0; iteration < Iterations && Volatile.Read(ref failures) == 0; iteration++)
		{
			CompiledDataQuery<CompiledProduct, int, CompiledProduct> compiled =
				DataQuery.Compile<CompiledProduct, int, CompiledProduct>(args =>
					DataQuery.For<CompiledProduct>().Where(p => p.CategoryId == args.Value).Build());

			using var start = new Barrier(threads);
			Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, worker =>
			{
				start.SignalAndWait();
				try
				{
					SqlQueryResult select = compiled.Bind(worker).BuildSelect(builder);
					SqlQueryResult count = compiled.Bind(worker).BuildCount(builder);

					if (string.IsNullOrEmpty(select.Sql) || select.Parameters is null || select.Parameters.Count != 1
						|| string.IsNullOrEmpty(count.Sql) || count.Parameters is null || count.Parameters.Count != 1)
					{
						Interlocked.Increment(ref failures);
					}
				}
				catch (NullReferenceException)
				{
					Interlocked.Increment(ref failures);
				}
			});
		}

		Assert.Equal(0, failures);
	}

	[Fact]
	public void Cached_Statement_Parameters_Should_Not_Be_Mutable_By_Callers()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, CompiledProduct>(() =>
				DataQuery.For<CompiledProduct>().Where(p => p.IsActive).Build());

		SqlQueryResult first = compiled.Bind().BuildSelect(builder);

		// A command interceptor receives this list; casting it back to a mutable collection must not
		// reach the statement cached for every later execution.
		if (first.Parameters is IList<SqlParameter> { IsReadOnly: false } mutable)
		{
			mutable.Clear();
		}

		SqlQueryResult second = compiled.Bind().BuildSelect(builder);
		Assert.Equal(builder.BuildSelect(compiled.Template).Parameters.Count, second.Parameters.Count);
	}

	/// <summary>
	/// Returns a fixed statement immediately. Only SELECT and COUNT are exercised.
	/// </summary>
	private sealed class InstantSqlBuilder(SqlQueryResult statement) : IDataSqlBuilder
	{
		private readonly MsDataSqlBuilder _inner = new();

		public SqlDialect Dialect => _inner.Dialect;

		public SqlQueryResult BuildSelect<TEntity, TResult>(IDataQuery<TEntity, TResult> query) where TEntity : class => statement;

		public SqlQueryResult BuildCount<TEntity, TResult>(IDataQuery<TEntity, TResult> query) where TEntity : class => statement;

		public SqlQueryResult BuildInsert<TEntity>(TEntity entity) where TEntity : class => _inner.BuildInsert(entity);

		public SqlQueryResult BuildInsertWithIdentity<TData, TIdentity>(TData data) where TData : class =>
			_inner.BuildInsertWithIdentity<TData, TIdentity>(data);

		public SqlQueryResult BuildInsertBatch<TEntity>(IEnumerable<TEntity> entities) where TEntity : class =>
			_inner.BuildInsertBatch(entities);

		public SqlQueryResult BuildUpdate<TEntity>(IDataQuery<TEntity, TEntity> query, DataUpdater<TEntity> updater) where TEntity : class =>
			_inner.BuildUpdate(query, updater);

		public SqlQueryResult BuildDelete<TEntity>(IDataQuery<TEntity, TEntity> query) where TEntity : class =>
			_inner.BuildDelete(query);
	}
}
