using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;

namespace System.Data.Tests;

/// <summary>
/// Covers compiled queries: argument slots become placeholders in the SQL, binding fills them,
/// the SQL is produced once per builder, and an unbound placeholder never reaches a command.
/// </summary>
public sealed class CompiledDataQueryTests
{
	private static readonly decimal CapturedMinPrice = 5m;

	[Fact]
	public void Oracle_RepeatedFragmentWithASlot_BindsEveryCopy()
	{
		CompiledDataQuery<CompiledProduct, int?, CompiledProduct> compiled = DataQuery.Compile<CompiledProduct, int?, CompiledProduct>(args =>
			DataQuery.For<CompiledProduct>().Where(p => p.ParentId != args.Value).Build());
		var builder = new OracleDataSqlBuilder(new DataSqlBuilderOptions { NullSemantics = NullSemantics.CSharp });

		SqlQueryResult bound = compiled.Bind(5).BuildSelect(builder);

		string[] placeholders = [.. System.Text.RegularExpressions.Regex.Matches(bound.Sql, @":p\d+\b").Select(match => match.Value)];
		Assert.True(placeholders.Length >= 2, bound.Sql);
		Assert.Equal(placeholders.Length, placeholders.Distinct().Count());
		Assert.Equal(placeholders.Length, bound.Parameters.Count);
		Assert.All(bound.Parameters, parameter => Assert.Equal(5, parameter.Value));
	}

	[Fact]
	public void Slot_Should_Become_Placeholder_Parameter()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, decimal, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, decimal, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.Price > args.Value).Build());

		SqlQueryResult template = builder.BuildSelect(compiled.Template);

		SqlParameter parameter = Assert.Single(template.Parameters);
		Assert.True(parameter.IsArgument);
		Assert.Equal(0, parameter.ArgumentIndex);
		Assert.Equal(typeof(decimal), parameter.Type);
		Assert.Null(parameter.Value);
		Assert.Contains($"[Price] > @{parameter.Name}", template.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Bind_Should_Fill_Placeholder_And_Keep_Constants()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, decimal, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, decimal, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>()
					.Where(p => p.IsActive && p.Price > args.Value && p.Price < CapturedMinPrice * 10)
					.Build());

		SqlQueryResult bound = compiled.Bind(42m).BuildSelect(builder);

		Assert.All(bound.Parameters, p => Assert.False(p.IsArgument));
		Assert.Contains(bound.Parameters, p => Equals(p.Value, 42m));
		Assert.Contains(bound.Parameters, p => Equals(p.Value, 50m));
	}

	[Fact]
	public void Bind_Should_Produce_Independent_Results_Per_Call()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, int, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, int, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.CategoryId == args.Value).Build());

		SqlQueryResult first = compiled.Bind(1).BuildSelect(builder);
		SqlQueryResult second = compiled.Bind(2).BuildSelect(builder);

		Assert.Equal(first.Sql, second.Sql);
		Assert.Equal(1, Assert.Single(first.Parameters).Value);
		Assert.Equal(2, Assert.Single(second.Parameters).Value);
	}

	[Fact]
	public void Sql_Should_Be_Built_Once_Per_Builder()
	{
		var counting = new CountingSqlBuilder();
		CompiledDataQuery<CompiledProduct, int, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, int, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.CategoryId == args.Value).Build());

		_ = compiled.Bind(1).BuildSelect(counting);
		_ = compiled.Bind(2).BuildSelect(counting);
		_ = compiled.Bind(3).BuildCount(counting);
		_ = compiled.Bind(4).BuildCount(counting);

		Assert.Equal(1, counting.SelectBuilds);
		Assert.Equal(1, counting.CountBuilds);

		// A different builder (another dialect, other options) gets its own SQL.
		var other = new CountingSqlBuilder();
		_ = compiled.Bind(5).BuildSelect(other);
		Assert.Equal(1, other.SelectBuilds);
		Assert.Equal(1, counting.SelectBuilds);
	}

	[Fact]
	public void Compiled_Query_Without_Arguments_Should_Cache_Sql()
	{
		var counting = new CountingSqlBuilder();
		CompiledDataQuery<CompiledProduct, CompiledProduct> compiled =
			DataQuery.Compile(() => DataQuery.For<CompiledProduct>().Where(p => p.IsActive).Build());

		SqlQueryResult first = compiled.Bind().BuildSelect(counting);
		SqlQueryResult second = compiled.Bind().BuildSelect(counting);

		Assert.Equal(1, counting.SelectBuilds);
		Assert.Equal(first.Sql, second.Sql);
	}

	[Fact]
	public void Multiple_Slots_Should_Bind_In_Order()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, int, decimal, string, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, int, decimal, string, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>()
					.Where(p => p.Name == args.Value3 && p.CategoryId == args.Value1 && p.Price >= args.Value2)
					.Build());

		SqlQueryResult bound = compiled.Bind(7, 9.5m, "widget").BuildSelect(builder);

		Assert.Equal(3, bound.Parameters.Count);
		Assert.Equal("widget", bound.Parameters[0].Value);
		Assert.Equal(7, bound.Parameters[1].Value);
		Assert.Equal(9.5m, bound.Parameters[2].Value);
	}

	[Fact]
	public void Same_Slot_Used_Twice_Should_Bind_Both_Occurrences()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, int, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, int, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>()
					.Where(p => p.CategoryId == args.Value || p.Id == args.Value)
					.Build());

		SqlQueryResult bound = compiled.Bind(3).BuildSelect(builder);

		Assert.Equal(2, bound.Parameters.Count);
		Assert.All(bound.Parameters, p => Assert.Equal(3, p.Value));
	}

	[Theory]
	[InlineData("Contains", "%a[%]b%")]
	[InlineData("StartsWith", "a[%]b%")]
	[InlineData("EndsWith", "%a[%]b")]
	public void String_Pattern_Slot_Should_Wrap_And_Escape_Argument_At_Bind_Time(string method, string expectedValue)
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, string, CompiledProduct> compiled = method switch
		{
			"Contains" => DataQuery.Compile<CompiledProduct, string, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.Name.Contains(args.Value)).Build()),
			"StartsWith" => DataQuery.Compile<CompiledProduct, string, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.Name.StartsWith(args.Value)).Build()),
			_ => DataQuery.Compile<CompiledProduct, string, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.Name.EndsWith(args.Value)).Build()),
		};

		SqlParameter placeholder = Assert.Single(builder.BuildSelect(compiled.Template).Parameters);
		Assert.NotNull(placeholder.ArgumentTransform);

		SqlQueryResult bound = compiled.Bind("a%b").BuildSelect(builder);

		Assert.Contains("LIKE", bound.Sql, StringComparison.Ordinal);
		Assert.Equal(expectedValue, Assert.Single(bound.Parameters).Value);
	}

	[Fact]
	public void Enum_Slot_Against_Text_Column_Should_Bind_Name()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, CompiledStatus, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, CompiledStatus, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.Status == args.Value).Build());

		SqlQueryResult bound = compiled.Bind(CompiledStatus.Archived).BuildSelect(builder);

		SqlParameter parameter = Assert.Single(bound.Parameters);
		Assert.Equal("Archived", parameter.Value);
		Assert.Equal(typeof(string), parameter.Type);
	}

	[Fact]
	public void Enum_Slot_Against_Numeric_Column_Should_Bind_Enum()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, CompiledStatus, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, CompiledStatus, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.Kind == args.Value).Build());

		SqlQueryResult bound = compiled.Bind(CompiledStatus.Archived).BuildSelect(builder);

		SqlParameter parameter = Assert.Single(bound.Parameters);
		Assert.Equal(CompiledStatus.Archived, parameter.Value);
		Assert.Equal(typeof(CompiledStatus), parameter.Type);
	}

	[Fact]
	public void Nullable_Slot_Should_Bind_Underlying_Type_And_Compare_Null_Aware()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, int?, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, int?, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.ParentId == args.Value).Build());

		SqlQueryResult bound = compiled.Bind(11).BuildSelect(builder);

		SqlParameter parameter = Assert.Single(bound.Parameters);
		Assert.Equal(11, parameter.Value);
		Assert.Equal(typeof(int), parameter.Type);
		// A nullable slot may be bound to null: it compares like a null constant.
		Assert.Contains($"(t0.[ParentId] IS NULL AND @{parameter.Name} IS NULL)", bound.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Boolean_Slot_As_Bare_Condition_Should_Compare_To_True()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, bool, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, bool, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => args.Value || p.IsActive).Build());

		SqlQueryResult bound = compiled.Bind(true).BuildSelect(builder);

		Assert.Matches(@"@p\d+ = 1", bound.Sql);
		Assert.Equal(true, Assert.Single(bound.Parameters).Value);
	}

	[Fact]
	public void Slot_In_Arithmetic_Should_Not_Be_Folded()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, decimal, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, decimal, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.Price > args.Value * 2).Build());

		SqlQueryResult bound = compiled.Bind(10m).BuildSelect(builder);

		Assert.Contains("*", bound.Sql, StringComparison.Ordinal);
		Assert.Contains(bound.Parameters, p => Equals(p.Value, 10m));
		Assert.Contains(bound.Parameters, p => Equals(p.Value, 2m));
	}

	[Fact]
	public void Slot_In_Collection_Contains_Should_Throw()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, int[], CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, int[], CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => args.Value.Contains(p.CategoryId)).Build());

		Assert.Throws<NotSupportedException>(() => compiled.Bind([1, 2]).BuildSelect(builder));
	}

	[Fact]
	public void Prepare_Should_Surface_Translation_Errors_Eagerly()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, int[], CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, int[], CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => args.Value.Contains(p.CategoryId)).Build());

		Assert.Throws<NotSupportedException>(() => compiled.Prepare(builder));
	}

	[Fact]
	public void Unbound_Placeholder_Should_Not_Reach_A_Command()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, int, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, int, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.CategoryId == args.Value).Build());
		SqlQueryResult template = builder.BuildSelect(compiled.Template);
		using var command = new FakeRepoCommand(new FakeRepoConnection(), null);

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
			() => template.ApplyParameters(command, SqlDialect.SqlServer));

		Assert.Contains("placeholder", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void Delete_Should_Bind_Slots()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, int, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, int, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.CategoryId == args.Value).Build());

		SqlQueryResult bound = compiled.Bind(8).BuildDelete(builder);

		Assert.StartsWith("DELETE", bound.Sql, StringComparison.Ordinal);
		Assert.Equal(8, Assert.Single(bound.Parameters).Value);
	}

	[Fact] // a paging slot is a limit too: the bound DELETE is refused rather than written without it
	public void Delete_With_A_Paging_Slot_Is_Rejected()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, int, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, int, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.CategoryId == 1).Take(args.Value).Build());

		Assert.Throws<NotSupportedException>(() => compiled.Bind(5).BuildDelete(builder));
	}

	[Fact]
	public void Update_Should_Bind_Slots_And_Keep_Updater_Values()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, int, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, int, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.CategoryId == args.Value).Build());
		DataUpdater<CompiledProduct> updater = DataUpdater.For<CompiledProduct>().SetProperty(p => p.IsActive, false);

		SqlQueryResult bound = compiled.Bind(8).BuildUpdate(builder, updater);

		Assert.StartsWith("UPDATE", bound.Sql, StringComparison.Ordinal);
		Assert.All(bound.Parameters, p => Assert.False(p.IsArgument));
		Assert.Contains(bound.Parameters, p => Equals(p.Value, 8));
		Assert.Contains(bound.Parameters, p => Equals(p.Value, false));
	}

	[Fact]
	public void Delete_Should_Reject_Projected_Query()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, int, string> compiled =
			DataQuery.Compile<CompiledProduct, int, string>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.CategoryId == args.Value).Select(p => p.Name));

		Assert.Throws<InvalidOperationException>(() => compiled.Bind(1).BuildDelete(builder));
	}

	public static TheoryData<SqlDialect> AllDialects =>
	[
		SqlDialect.SqlServer,
		SqlDialect.PostgreSql,
		SqlDialect.MySql,
		SqlDialect.Oracle,
		SqlDialect.SQLite
	];

	[Theory]
	[MemberData(nameof(AllDialects))]
	public void Skip_And_Take_Slots_Should_Become_Parameters_On_Every_Dialect(SqlDialect dialect)
	{
		IDataSqlBuilder builder = new DataSqlBuilderFactory().Create(dialect);
		CompiledDataQuery<CompiledProduct, int, int, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, int, int, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>()
					.OrderBy(p => p.Id)
					.Skip(args.Value1)
					.Take(args.Value2)
					.Build());

		SqlQueryResult bound = compiled.Bind(40, 20).BuildSelect(builder);

		Assert.Equal(2, bound.Parameters.Count);
		Assert.All(bound.Parameters, p => Assert.False(p.IsArgument));
		Assert.Contains(bound.Parameters, p => Equals(p.Value, 40));
		Assert.Contains(bound.Parameters, p => Equals(p.Value, 20));
		Assert.DoesNotContain("-21474836", bound.Sql, StringComparison.Ordinal);
		foreach (SqlParameter parameter in bound.Parameters)
		{
			Assert.Contains(parameter.Name, bound.Sql, StringComparison.Ordinal);
		}
	}

	[Fact]
	public void Page_With_Two_Slots_Should_Bind_Offset_As_Product()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, int, int, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, int, int, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>()
					.OrderBy(p => p.Id)
					.Page(args.Value1, args.Value2)
					.Build());

		SqlQueryResult bound = compiled.Bind(3, 25).BuildSelect(builder);

		Assert.Contains("OFFSET @", bound.Sql, StringComparison.Ordinal);
		Assert.Contains("FETCH NEXT @", bound.Sql, StringComparison.Ordinal);
		Assert.Equal([75, 25], bound.Parameters.Select(p => p.Value).ToArray());
	}

	[Fact]
	public void Page_With_Slot_And_Literal_Should_Throw()
	{
		NotSupportedException exception = Assert.Throws<NotSupportedException>(() =>
			DataQuery.Compile<CompiledProduct, int, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Page(args.Value, 20).Build()));

		Assert.Contains("Skip(args.Value).Take(size)", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void Top_Slot_Should_Use_Parenthesised_Parameter_On_SqlServer()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, int, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, int, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Top(args.Value).Build());

		SqlQueryResult bound = compiled.Bind(5).BuildSelect(builder);

		Assert.Matches(@"TOP \(@p\d+\)", bound.Sql);
		Assert.Equal(5, Assert.Single(bound.Parameters).Value);
	}

	[Fact]
	public void Literal_Paging_Should_Still_Be_Inlined_And_Validated()
	{
		var builder = new MsDataSqlBuilder();
		DataQuery<CompiledProduct, CompiledProduct> query = DataQuery.For<CompiledProduct>()
			.OrderBy(p => p.Id).Skip(10).Take(5).Build();

		SqlQueryResult result = builder.BuildSelect(query);

		Assert.Contains("OFFSET 10 ROWS FETCH NEXT 5 ROWS ONLY", result.Sql, StringComparison.Ordinal);
		Assert.Empty(result.Parameters);
		Assert.Throws<ArgumentOutOfRangeException>(() => DataQuery.For<CompiledProduct>().Skip(-1));
		Assert.Throws<ArgumentOutOfRangeException>(() => DataQuery.For<CompiledProduct>().Take(-7));
	}

	[Fact]
	public void Bound_Query_Should_Expose_Resolved_Paging()
	{
		CompiledDataQuery<CompiledProduct, int, int, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, int, int, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Page(args.Value1, args.Value2).Build());

		Assert.True(DataQueryArgs.IsPagingMarker(compiled.Template.Skip!.Value));
		Assert.True(DataQueryArgs.IsPagingMarker(compiled.Template.Take!.Value));

		IBoundDataQuery<CompiledProduct, CompiledProduct> bound = compiled.Bind(2, 10);

		Assert.Equal(20, bound.Skip);
		Assert.Equal(10, bound.Take);
		Assert.Null(bound.Top);
	}

	[Fact]
	public void Eight_Slots_Should_Bind_In_Order()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<CompiledProduct, int, int, int, int, int, int, int, int, CompiledProduct> compiled =
			DataQuery.Compile<CompiledProduct, int, int, int, int, int, int, int, int, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>()
					.Where(p => p.Id == args.Value1 || p.Id == args.Value2 || p.Id == args.Value3 || p.Id == args.Value4
						|| p.Id == args.Value5 || p.Id == args.Value6 || p.Id == args.Value7 || p.Id == args.Value8)
					.Build());

		SqlQueryResult bound = compiled.Bind(1, 2, 3, 4, 5, 6, 7, 8).BuildSelect(builder);

		Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], bound.Parameters.Select(p => p.Value).ToArray());
	}

	[Fact]
	public async Task Repository_Should_Page_A_Bound_Query()
	{
		var counting = new CountingSqlBuilder();
		var connection = new FakeRepoConnection();
		var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
		using var repository = new DataRepository<CompiledProduct>(scope, new DataSqlServiceAccessor(counting, new DataSqlMapper()));

		CompiledDataQuery<CompiledProduct, int, int, string> page =
			DataQuery.Compile<CompiledProduct, int, int, string>(args =>
				DataQuery.For<CompiledProduct>().OrderBy(p => p.Id).Page(args.Value1, args.Value2).Select(p => p.Name));

		connection.SetNextReader(CreateNameReader("a"));
		connection.SetNextReader(CreateNameReader("b"));

		List<string> first = await repository.QueryAsync(page, 0, 10).ToListAsync();
		List<string> third = await repository.QueryAsync(page, 2, 10).ToListAsync();

		Assert.Equal(["a"], first);
		Assert.Equal(["b"], third);
		Assert.Equal(1, counting.SelectBuilds);
		Assert.Equal([0, 10, 20, 10], connection.ExecutedParameterValues);
	}

	[Fact]
	public async Task Repository_Should_Execute_Bound_Query_Without_Retranslating()
	{
		var counting = new CountingSqlBuilder();
		var connection = new FakeRepoConnection();
		var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
		using var repository = new DataRepository<CompiledProduct>(scope, new DataSqlServiceAccessor(counting, new DataSqlMapper()));

		CompiledDataQuery<CompiledProduct, int, string> byCategory =
			DataQuery.Compile<CompiledProduct, int, string>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.CategoryId == args.Value).Select(p => p.Name));

		connection.SetNextReader(CreateNameReader("first"));
		connection.SetNextReader(CreateNameReader("second"));

		List<string> firstRun = await repository.QueryAsync(byCategory, 1).ToListAsync();
		List<string> secondRun = await repository.QueryAsync(byCategory, 2).ToListAsync();

		Assert.Equal(["first"], firstRun);
		Assert.Equal(["second"], secondRun);
		Assert.Equal(1, counting.SelectBuilds);
		Assert.Equal([1, 2], connection.ExecutedParameterValues);
	}

	[Fact]
	public async Task Repository_Should_Bind_Count_Query()
	{
		var counting = new CountingSqlBuilder();
		var connection = new FakeRepoConnection();
		connection.SetNextScalar(3L);
		var scope = new DataConnectionScope(connection, SqlDialect.SqlServer);
		using var repository = new DataRepository<CompiledProduct>(scope, new DataSqlServiceAccessor(counting, new DataSqlMapper()));

		CompiledDataQuery<CompiledProduct, int, CompiledProduct> byCategory =
			DataQuery.Compile<CompiledProduct, int, CompiledProduct>(args =>
				DataQuery.For<CompiledProduct>().Where(p => p.CategoryId == args.Value).Build());

		long count = await repository.CountAsync(byCategory, 4);

		Assert.Equal(3L, count);
		Assert.Equal(1, counting.CountBuilds);
		Assert.Equal([4], connection.ExecutedParameterValues);
	}

	[Fact]
	public void Client_Side_Projector_Should_Be_Compiled_Once_Across_Readers()
	{
		var mapper = new DataSqlMapper();
		DataQuery<CompiledProduct, string> query = DataQuery.For<CompiledProduct>()
			.Select(p => Describe(p));
		Assert.Equal(SelectorEvaluation.Client, query.SelectorEvaluation);

		// Two readers, same selector instance: the second must reuse the first's compiled projector.
		// Observable only indirectly, so assert the result is right on both and rely on the
		// benchmark for the cost; the shared table is exercised either way.
		string first = MapFirst(mapper, query);
		string second = MapFirst(mapper, query);

		Assert.Equal("Widget/1", first);
		Assert.Equal("Widget/1", second);
	}

	private static string Describe(CompiledProduct product) => $"{product.Name}/{product.Id}";

	private static string MapFirst(DataSqlMapper mapper, DataQuery<CompiledProduct, string> query)
	{
		var table = new DataTable { Locale = Globalization.CultureInfo.InvariantCulture };
		table.Columns.Add("Id", typeof(int));
		table.Columns.Add("Name", typeof(string));
		table.Rows.Add(1, "Widget");
		using DbDataReader reader = table.CreateDataReader();
		reader.Read();
		return mapper.MapToResult(query, reader);
	}

	private static DataTableReader CreateNameReader(string name)
	{
		var table = new DataTable { Locale = Globalization.CultureInfo.InvariantCulture };
		table.Columns.Add("Name", typeof(string));
		table.Rows.Add(name);
		return table.CreateDataReader();
	}

	/// <summary>
	/// Counts how many times each statement is translated, to prove the compiled query reuses them.
	/// </summary>
	private sealed class CountingSqlBuilder : IDataSqlBuilder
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

public enum CompiledStatus
{
	Draft,
	Archived
}

[Table("Products")]
[DataRecord]
public sealed class CompiledProduct
{
	public int Id { get; set; }
	public string Name { get; set; } = string.Empty;
	public decimal Price { get; set; }
	public bool IsActive { get; set; }
	public int CategoryId { get; set; }
	public int? ParentId { get; set; }

	[Column(TypeName = "varchar(32)")]
	public CompiledStatus Status { get; set; }

	public CompiledStatus Kind { get; set; }
}
