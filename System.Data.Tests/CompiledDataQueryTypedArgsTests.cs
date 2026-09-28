using System.ComponentModel.DataAnnotations.Schema;

namespace System.Data.Tests;

/// <summary>
/// Covers compiled queries whose arguments are a <c>[DataQueryArgs]</c> type of the user's:
/// properties become slots, <c>int</c> properties drive paging, <c>Bind</c> reads the instance, and
/// a type the generator did not process must be registered by hand or is rejected.
/// </summary>
public sealed class CompiledDataQueryTypedArgsTests
{
	private static readonly CompiledDataQuery<TypedProduct, ProductFilter, TypedProduct> Search =
		DataQuery.Compile<TypedProduct, ProductFilter, TypedProduct>(args =>
			DataQuery.For<TypedProduct>()
				.Where(p => p.Price > args.MinPrice && p.CategoryId == args.CategoryId && p.Name.Contains(args.NamePart))
				.OrderBy(p => p.Id)
				.Page(args.PageIndex, args.PageSize)
				.Build());

	[Fact]
	public void Properties_Should_Become_Placeholders_In_Declaration_Order()
	{
		var builder = new MsDataSqlBuilder();

		SqlQueryResult template = builder.BuildSelect(Search.Template);

		// MinPrice(0), CategoryId(1), NamePart(2) in the WHERE; then OFFSET = PageIndex(3) * PageSize(4), FETCH = PageSize(4).
		Assert.Equal([0, 1, 2, 3, 4], template.Parameters.Select(p => p.ArgumentIndex).ToArray());
		Assert.All(template.Parameters, p => Assert.True(p.IsArgument));
		Assert.Contains("OFFSET @", template.Sql, StringComparison.Ordinal);
		Assert.Contains("FETCH NEXT @", template.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Bind_Should_Read_The_Instance()
	{
		var builder = new MsDataSqlBuilder();
		var filter = new ProductFilter(MinPrice: 9.5m, CategoryId: 4, NamePart: "wid", PageIndex: 2, PageSize: 25);

		SqlQueryResult bound = Search.Bind(filter).BuildSelect(builder);

		Assert.All(bound.Parameters, p => Assert.False(p.IsArgument));
		Assert.Equal([9.5m, 4, "%wid%", 50, 25], bound.Parameters.Select(p => p.Value).ToArray());
	}

	[Fact]
	public void Bound_Query_Should_Expose_Resolved_Paging()
	{
		IBoundDataQuery<TypedProduct, TypedProduct> bound = Search.Bind(new ProductFilter(1m, 1, "a", PageIndex: 3, PageSize: 10));

		Assert.Equal(30, bound.Skip);
		Assert.Equal(10, bound.Take);
	}

	[Fact]
	public void Sql_Should_Be_Built_Once_Per_Builder()
	{
		var counting = new CountingBuilder();

		_ = Search.Bind(new ProductFilter(1m, 1, "a", 0, 10)).BuildSelect(counting);
		_ = Search.Bind(new ProductFilter(2m, 2, "b", 1, 10)).BuildSelect(counting);

		Assert.Equal(1, counting.SelectBuilds);
	}

	[Fact]
	public void Mutable_Class_With_Setters_Should_Work_Too()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<TypedProduct, MutableFilter, string> compiled =
			DataQuery.Compile<TypedProduct, MutableFilter, string>(args =>
				DataQuery.For<TypedProduct>()
					.Where(p => p.IsActive == args.OnlyActive)
					.OrderBy(p => p.Name)
					.Skip(args.Offset)
					.Take(args.Limit)
					.Select(p => p.Name));

		SqlQueryResult bound = compiled.Bind(new MutableFilter { OnlyActive = true, Offset = 100, Limit = 5 }).BuildSelect(builder);

		Assert.Equal([true, 100, 5], bound.Parameters.Select(p => p.Value).ToArray());
	}

	[Fact]
	public void Generic_Holder_Overload_Should_Still_Resolve_For_Scalar_Argument()
	{
		var builder = new MsDataSqlBuilder();

		// TArg = decimal is not an IDataQueryArgs, so this must pick the DataQueryArgs<decimal> overload.
		CompiledDataQuery<TypedProduct, decimal, TypedProduct> compiled =
			DataQuery.Compile<TypedProduct, decimal, TypedProduct>(args =>
				DataQuery.For<TypedProduct>().Where(p => p.Price > args.Value).Build());

		SqlQueryResult bound = compiled.Bind(3m).BuildSelect(builder);

		Assert.Equal(3m, Assert.Single(bound.Parameters).Value);
	}

	[Fact]
	public void Hand_Written_ReadSlots_Should_Be_Used()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<TypedProduct, HandReadFilter, TypedProduct> compiled =
			DataQuery.Compile<TypedProduct, HandReadFilter, TypedProduct>(args =>
				DataQuery.For<TypedProduct>()
					.Where(p => p.Name.StartsWith(args.Term))
					.OrderBy(p => p.Id)
					.Page(args.PageIndex, args.PageSize)
					.Build());

		SqlQueryResult bound = compiled.Bind(new HandReadFilter(2, 10, "ab")).BuildSelect(builder);

		Assert.Equal(["ab%", 20, 10], bound.Parameters.Select(p => p.Value).ToArray());
	}

	[Fact]
	public void Misordered_ReadSlots_Should_Be_Rejected_At_Compile()
	{
		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
			DataQuery.Compile<TypedProduct, MisorderedFilter, TypedProduct>(args =>
				DataQuery.For<TypedProduct>().Page(args.PageIndex, args.PageSize).Build()));

		Assert.Contains("paging marker", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void Unregistered_Type_Should_Be_Rejected_At_Compile()
	{
		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
			DataQuery.Compile<TypedProduct, UnregisteredFilter, TypedProduct>(args =>
				DataQuery.For<TypedProduct>().Top(args.Top).Build()));

		Assert.Contains("not a registered", exception.Message, StringComparison.Ordinal);
		Assert.Contains("[DataQueryArgs]", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void Manually_Registered_Type_Should_Work_Without_The_Generator()
	{
		DataQueryArgs.Register<ManualFilter>(static () => new ManualFilter(DataQueryArgs.PagingMarker(0), default!), "Top", "Term");
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<TypedProduct, ManualFilter, TypedProduct> compiled =
			DataQuery.Compile<TypedProduct, ManualFilter, TypedProduct>(args =>
				DataQuery.For<TypedProduct>().Where(p => p.Name.StartsWith(args.Term)).Top(args.Top).Build());

		SqlQueryResult bound = compiled.Bind(new ManualFilter(5, "ab")).BuildSelect(builder);

		Assert.Equal([5, "ab%"], bound.Parameters.Select(p => p.Value).ToArray());
	}

	[Fact]
	public void Extension_Methods_Should_Accept_The_Filter()
	{
		var counting = new CountingBuilder();
		var connection = new FakeRepoConnection();
		var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
		using var repository = new DataRepository<TypedProduct>(scope, new DataSqlServiceAccessor(counting, new DataSqlMapper()));
		connection.SetNextScalar(7L);

		long count = repository.CountAsync(Search, new ProductFilter(1m, 2, "x", 0, 10)).GetAwaiter().GetResult();

		Assert.Equal(7L, count);
		Assert.Equal(1, counting.CountBuilds);
		Assert.Equal([1m, 2, "%x%"], connection.ExecutedParameterValues);
	}

	private sealed class CountingBuilder : IDataSqlBuilder
	{
		private readonly MsDataSqlBuilder _inner = new();

		public int SelectBuilds { get; private set; }
		public int CountBuilds { get; private set; }

		public SqlDialect Dialect => _inner.Dialect;

		public SqlQueryResult BuildSelect<TEntity, TResult>(IDataQuery<TEntity, TResult> query) where TEntity : class
		{
			SelectBuilds++;
			return _inner.BuildSelect(query);
		}

		public SqlQueryResult BuildCount<TEntity, TResult>(IDataQuery<TEntity, TResult> query) where TEntity : class
		{
			CountBuilds++;
			return _inner.BuildCount(query);
		}

		public SqlQueryResult BuildInsert<TEntity>(TEntity entity) where TEntity : class => _inner.BuildInsert(entity);

		public SqlQueryResult BuildInsertWithIdentity<TData, TIdentity>(TData data) where TData : class =>
			_inner.BuildInsertWithIdentity<TData, TIdentity>(data);

		public SqlQueryResult BuildInsertBatch<TEntity>(IEnumerable<TEntity> entities) where TEntity : class =>
			_inner.BuildInsertBatch(entities);

		public SqlQueryResult BuildUpdate<TEntity>(IDataQuery<TEntity, TEntity> query, DataUpdater<TEntity> updater) where TEntity : class =>
			_inner.BuildUpdate(query, updater);

		public SqlQueryResult BuildDelete<TEntity>(IDataQuery<TEntity, TEntity> query) where TEntity : class =>
			_inner.BuildDelete(query);

		public SqlQueryResult BuildUpdateByKey<TEntity>(TEntity entity) where TEntity : class =>
			_inner.BuildUpdateByKey(entity);

		public SqlQueryResult BuildDeleteByKey<TEntity>(TEntity entity) where TEntity : class =>
			_inner.BuildDeleteByKey(entity);
	}
}

[DataQueryArgs]
public sealed partial record ProductFilter(decimal MinPrice, int CategoryId, string NamePart, int PageIndex, int PageSize);

[DataQueryArgs]
public sealed partial class MutableFilter
{
	public bool OnlyActive { get; set; }
	public int Offset { get; set; }
	public int Limit { get; set; }
}

[DataQueryArgs]
public sealed partial record HandReadFilter(int PageIndex, int PageSize, string Term)
{
	public object?[] ReadSlots() => [PageIndex, PageSize, Term];
}

[DataQueryArgs]
public sealed partial record MisorderedFilter(int PageIndex, int PageSize)
{
	public object?[] ReadSlots() => [PageSize, PageIndex];
}

/// <summary>Registered by hand, without the generator.</summary>
public sealed record ManualFilter(int Top, string Term) : IDataQueryArgs
{
	public object?[] ReadSlots() => [Top, Term];
}

/// <summary>Neither generated nor registered.</summary>
public sealed record UnregisteredFilter(int Top) : IDataQueryArgs
{
	public object?[] ReadSlots() => [Top];
}

[Table("Products")]
[DataRecord]
public sealed class TypedProduct
{
	public int Id { get; set; }
	public string Name { get; set; } = string.Empty;
	public decimal Price { get; set; }
	public bool IsActive { get; set; }
	public int CategoryId { get; set; }
}
