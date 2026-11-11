namespace System.Data.Tests;

/// <summary>The SQL each built-in dialect definition writes.</summary>
public sealed class SqlDialectDefinitionTests
{
	private static SqlDialectDefinition Definition(string dialect) => dialect switch
	{
		"Ms" => SqlDialectDefinition.SqlServer,
		"Postgre" => SqlDialectDefinition.PostgreSql,
		"My" => SqlDialectDefinition.MySql,
		"Oracle" => SqlDialectDefinition.Oracle,
		_ => SqlDialectDefinition.Sqlite,
	};

	private static string Write(string dialect, Action<SqlDialectDefinition, SqlWriter, Func<string, SqlFragment>> write)
	{
		SqlDialectDefinition definition = Definition(dialect);
		SqlWriter writer = Writers.Create(definition);
		write(definition, writer, text => writer.Literal(text));
		return writer.ToString();
	}

	private static SqlFragment? Optional(Func<string, SqlFragment> literal, string? text) => text is null ? null : literal(text);

	[Fact]
	public void SharedInstances_AreTheBuiltIns()
	{
		Assert.IsType<SqlServerDialect>(SqlDialectDefinition.SqlServer);
		Assert.IsType<PostgreSqlDialect>(SqlDialectDefinition.PostgreSql);
		Assert.IsType<MySqlDialect>(SqlDialectDefinition.MySql);
		Assert.IsType<OracleDialect>(SqlDialectDefinition.Oracle);
		Assert.IsType<SqliteDialect>(SqlDialectDefinition.Sqlite);
		Assert.Same(SqlDialectDefinition.Oracle, SqlDialectDefinition.Oracle);
	}

	[Theory]
	[InlineData("Ms", SqlDialect.SqlServer, "@", 2100, 1000, 2000, "1", "", true, false)]
	[InlineData("Postgre", SqlDialect.PostgreSql, "@", 65535, int.MaxValue, 10000, "TRUE", "", true, false)]
	[InlineData("My", SqlDialect.MySql, "@", 65535, int.MaxValue, 10000, "1", "", true, false)]
	[InlineData("Oracle", SqlDialect.Oracle, ":", 65535, 1000, 1000, "1", " FROM DUAL", true, true)]
	[InlineData("Lite", SqlDialect.SQLite, "@", 32766, int.MaxValue, 900, "1", "", false, false)]
	public void Data_MatchesTodaysBuilders(
		string dialect,
		SqlDialect expectedDialect,
		string prefix,
		int maxParameters,
		int maxRows,
		int maxIn,
		string trueLiteral,
		string existsFrom,
		bool rightAndFullJoins,
		bool emptyStringIsNull)
	{
		SqlDialectDefinition definition = Definition(dialect);

		Assert.Equal(expectedDialect, definition.Dialect);
		Assert.Equal(prefix, definition.ParameterPrefix);
		Assert.Equal(maxParameters, definition.MaxParametersPerCommand);
		Assert.Equal(maxRows, definition.MaxRowsPerInsert);
		Assert.Equal(maxIn, definition.MaxInClauseValues);
		Assert.Equal(trueLiteral, definition.TrueLiteral);
		Assert.Equal(existsFrom, definition.ExistsFromClause);
		Assert.Equal(rightAndFullJoins, definition.SupportsRightAndFullJoins);
		Assert.Equal(emptyStringIsNull, definition.EmptyStringIsNull);
	}

	[Theory]
	[InlineData("Ms", "20", "10", false, " ORDER BY (SELECT NULL) OFFSET 20 ROWS FETCH NEXT 10 ROWS ONLY")]
	[InlineData("Ms", null, "10", true, " OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY")]
	[InlineData("Postgre", "0", "10", false, " LIMIT 10")]
	[InlineData("My", "20", null, false, " LIMIT 18446744073709551615 OFFSET 20")]
	[InlineData("Oracle", null, "10", false, " OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY")]
	[InlineData("Oracle", "0", null, true, "")]
	[InlineData("Oracle", "0", null, false, "")]
	[InlineData("Oracle", "20", null, false, " OFFSET 20 ROWS")]
	[InlineData("Lite", "20", null, false, " LIMIT -1 OFFSET 20")]
	[InlineData("Lite", "@p1", "@p0", true, " LIMIT @p0 OFFSET @p1")]
	public void Paging(string dialect, string? skip, string? take, bool hasOrderBy, string expected) =>
		Assert.Equal(expected, Write(dialect, (d, w, f) => d.WritePaging(w, Optional(f, skip), Optional(f, take), hasOrderBy)));

	[Theory]
	[InlineData("Ms", SqlTrimKind.Both, null, "LTRIM(RTRIM(x))")]
	[InlineData("Ms", SqlTrimKind.Both, "c", "TRIM(c FROM x)")]
	[InlineData("Postgre", SqlTrimKind.Both, "c", "BTRIM(x, c)")]
	[InlineData("My", SqlTrimKind.End, "c", "TRIM(TRAILING c FROM x)")]
	[InlineData("Oracle", SqlTrimKind.Both, "c", "LTRIM(RTRIM(x, c), c)")]
	[InlineData("Lite", SqlTrimKind.Start, "c", "ltrim(x, c)")]
	[InlineData("Lite", SqlTrimKind.Start, null, "LTRIM(x)")]
	public void Trim(string dialect, SqlTrimKind kind, string? characters, string expected) =>
		Assert.Equal(expected, Write(dialect, (d, w, f) => d.WriteTrim(w, kind, f("x"), Optional(f, characters), characters is null ? 0 : 1)));

	[Fact]
	public void MySqlTrim_OfASet_Throws() =>
		Assert.Throws<NotSupportedException>(() => Write("My", (d, w, f) => d.WriteTrim(w, SqlTrimKind.Both, f("x"), f("c"), 2)));

	[Theory]
	[InlineData("Ms", StringComparison.Ordinal, SqlLikeKind.Contains, "(x COLLATE Latin1_General_100_BIN2 LIKE p)")]
	[InlineData("Ms", StringComparison.OrdinalIgnoreCase, SqlLikeKind.Contains, "(LOWER(x) LIKE LOWER(p))")]
	[InlineData("Postgre", StringComparison.OrdinalIgnoreCase, SqlLikeKind.Contains, "(x ILIKE p)")]
	[InlineData("My", StringComparison.Ordinal, SqlLikeKind.Contains, "(x COLLATE utf8mb4_bin LIKE p)")]
	[InlineData("Oracle", null, SqlLikeKind.Contains, "(x LIKE p ESCAPE '\\')")]
	[InlineData("Lite", null, SqlLikeKind.StartsWith, "(substr(x, 1, length(v)) = v)")]
	[InlineData("Lite", null, SqlLikeKind.EndsWith, "(length(v) = 0 OR substr(x, -length(v)) = v)")]
	[InlineData("Lite", StringComparison.OrdinalIgnoreCase, SqlLikeKind.Contains, "(x LIKE p ESCAPE '\\')")]
	public void Like(string dialect, StringComparison? comparison, SqlLikeKind kind, string expected) =>
		Assert.Equal(expected, Write(dialect, (d, w, f) => d.WriteLike(w, kind, comparison, f("x"), f("p"), f("v"))));

	[Theory]
	[InlineData("Ms", "a[b%_", "a[[]b[%][_]")]
	[InlineData("Postgre", @"a\b%_", @"a\\b\%\_")]
	[InlineData("My", @"a\b%_", @"a\\b\%\_")]
	[InlineData("Oracle", @"a\b%_", @"a\\b\%\_")]
	[InlineData("Lite", @"a\b%_", @"a\\b\%\_")]
	public void EscapeLikePattern_PerDialect(string dialect, string value, string expected) =>
		Assert.Equal(expected, Definition(dialect).EscapeLikePattern(value));

	[Theory]
	[InlineData("Ms", "a]b", "[a]]b]")]
	[InlineData("Ms", "[a]", "[a]")]
	[InlineData("Postgre", "\"a\"", "\"a\"")]
	[InlineData("My", "a`b", "`a``b`")]
	[InlineData("Oracle", "a\"b", "\"a\"\"b\"")]
	[InlineData("Lite", "a", "\"a\"")]
	public void QuoteIdentifier_PerDialect(string dialect, string identifier, string expected) =>
		Assert.Equal(expected, Definition(dialect).QuoteIdentifier(identifier));

	[Fact]
	public void OracleDayOfWeek_IsSundayZero_BeforeTheEpochToo() =>
		Assert.Equal(
			"MOD(MOD(TRUNC(x) - DATE '1970-01-04', 7) + 7, 7)",
			Write("Oracle", (d, w, f) => d.WriteDatePart(w, SqlDatePart.DayOfWeek, f("x"))));

	[Theory]
	[InlineData("Ms", "INSERT INTO t (c) OUTPUT INSERTED.a, INSERTED.b VALUES (v)")]
	[InlineData("Postgre", "INSERT INTO t (c) VALUES (v) RETURNING a, b")]
	[InlineData("Lite", "INSERT INTO t (c) VALUES (v) RETURNING a, b")]
	[InlineData("My", "INSERT INTO t (c) VALUES (v); SELECT a, b FROM t WHERE id = LAST_INSERT_ID()")]
	[InlineData("Oracle", "INSERT INTO t (c) VALUES (v) RETURNING a, b INTO :p0, :p1")]
	public void InsertReturning(string dialect, string expected)
	{
		SqlDialectDefinition definition = Definition(dialect);
		SqlWriter writer = Writers.Create(definition);

		definition.WriteInsertReturning(writer, new SqlInsertReturning("t", "(c)", "(v)", [new("a", typeof(int)), new("b", typeof(string))], "id", writer.Literal("k = 1")));
		SqlQueryResult result = Writers.Result(writer);

		Assert.Equal(expected, result.Sql);
		if (dialect == "Oracle")
		{
			Assert.All(result.Parameters, parameter => Assert.Equal(ParameterDirection.Output, parameter.Direction));
			Assert.Equal([typeof(int), typeof(string)], result.Parameters.Select(parameter => parameter.Type));
			Assert.Equal([0, 32767], result.Parameters.Select(parameter => parameter.Size));
		}
		else
		{
			Assert.Empty(result.Parameters);
		}
	}

	[Fact]
	public void MySqlInsertReturning_WithoutIdentity_SelectsByKey()
	{
		SqlWriter writer = Writers.Create(SqlDialectDefinition.MySql);

		SqlDialectDefinition.MySql.WriteInsertReturning(writer, new SqlInsertReturning("t", "(c)", "(v)", [new("a", typeof(int))], null, writer.Literal("k = 1")));

		Assert.Equal("INSERT INTO t (c) VALUES (v); SELECT a FROM t WHERE k = 1", writer.ToString());
	}

	[Theory]
	[InlineData("Ms", "UPDATE t SET s = 1 OUTPUT INSERTED.v WHERE w = 2")]
	[InlineData("Postgre", "UPDATE t SET s = 1 WHERE w = 2 RETURNING v")]
	[InlineData("Lite", "UPDATE t SET s = 1 WHERE w = 2 RETURNING v")]
	[InlineData("My", "UPDATE t SET s = 1 WHERE w = 2; SELECT v FROM t WHERE k = 1 AND ROW_COUNT() > 0")]
	[InlineData("Oracle", "UPDATE t SET s = 1 WHERE w = 2 RETURNING v INTO :p0")]
	public void UpdateReturning(string dialect, string expected)
	{
		SqlDialectDefinition definition = Definition(dialect);
		SqlWriter writer = Writers.Create(definition);

		definition.WriteUpdateReturning(writer, new SqlUpdateReturning("t", writer.Literal("s = 1"), writer.Literal("w = 2"), [new("v", typeof(byte[]))], writer.Literal("k = 1")));
		SqlQueryResult result = Writers.Result(writer);

		Assert.Equal(expected, result.Sql);
		if (dialect == "Oracle")
		{
			SqlParameter output = Assert.Single(result.Parameters);
			Assert.Equal(ParameterDirection.Output, output.Direction);
			Assert.Equal(typeof(byte[]), output.Type);
			Assert.Equal(2000, output.Size);
		}
	}

	private sealed class NoIdentityDialect : SqlDialectDefinition
	{
		public override SqlDialect Dialect => SqlDialect.MySql;

		public override string ParameterPrefix => "@";

		public override string LimitKeyword => "LIMIT";

		public override bool LimitBeforeColumns => false;

		public override string QuoteIdentifier(string identifier) => identifier;

		public override void WritePaging(SqlWriter writer, SqlFragment? skip, SqlFragment? take, bool hasOrderBy)
		{
		}
	}

	[Fact]
	public void CustomDefinitionWithoutReturningOverride_Throws()
	{
		SqlWriter writer = Writers.Create();

		Assert.Throws<NotSupportedException>(() =>
			new NoIdentityDialect().WriteInsertReturning(writer, new SqlInsertReturning("t", "(c)", "(v)", [new("id", typeof(int))], "id", writer.Literal("k = 1"))));
		Assert.Throws<NotSupportedException>(() =>
			new NoIdentityDialect().WriteUpdateReturning(writer, new SqlUpdateReturning("t", writer.Literal("s = 1"), writer.Literal("w = 2"), [new("v", typeof(int))], writer.Literal("k = 1"))));
	}

	[Fact]
	public void OracleInsertBatch_IsInsertSelectUnionAll() =>
		Assert.Equal(
			"INSERT INTO t (c) SELECT a FROM DUAL UNION ALL SELECT b FROM DUAL",
			Write("Oracle", (d, w, f) => d.WriteInsertBatch(w, "t", "(c)", ["(a)", "(b)"])));

	[Fact]
	public void CollectionMembership_PerDialect()
	{
		var tableTypes = new DataSqlBuilderOptions { CollectionParameterThreshold = 3, ConfigureTableValuedParameter = static (_, _) => { } };
		tableTypes.TableTypeNames[typeof(int)] = "dbo.IntList";
		var arrays = new DataSqlBuilderOptions { CollectionParameterThreshold = 3 };

		SqlQueryResult ms = Membership(SqlDialectDefinition.SqlServer, tableTypes, requireProviderBinding: false);
		SqlQueryResult postgre = Membership(SqlDialectDefinition.PostgreSql, arrays, requireProviderBinding: false);
		SqlQueryResult lite = Membership(SqlDialectDefinition.Sqlite, new DataSqlBuilderOptions(), requireProviderBinding: false);

		Assert.Equal("(c IN (SELECT * FROM @p0))", ms.Sql);
		Assert.Equal(SqlParameterKind.TableValued, Assert.Single(ms.Parameters).Kind);
		Assert.Equal("(c = ANY(@p0))", postgre.Sql);
		Assert.Equal(SqlParameterKind.Array, Assert.Single(postgre.Parameters).Kind);
		Assert.Equal("(c IN (@p0, @p1, @p2))", lite.Sql);
		Assert.Throws<NotSupportedException>(() => Membership(SqlDialectDefinition.Sqlite, new DataSqlBuilderOptions(), requireProviderBinding: true));
	}

	private static SqlQueryResult Membership(SqlDialectDefinition definition, DataSqlBuilderOptions options, bool requireProviderBinding)
	{
		SqlWriter writer = Writers.Create(definition);
		definition.WriteCollectionMembership(writer, writer.Literal("c"), Writers.ValueSet([1, 2, 3], requireProviderBinding), options);
		return Writers.Result(writer);
	}

	[Fact]
	public void LiteralZero() => Assert.True(new SqlWriter(SqlDialectDefinition.Sqlite).Literal("0").IsLiteralZero);

	[Fact]
	public void SqlServerTakeWithoutSkip() =>
		Assert.EndsWith(
			" ORDER BY (SELECT NULL) OFFSET 0 ROWS FETCH NEXT 5 ROWS ONLY",
			new DataSqlBuilder(new FetchOnlyDialect(), new DataSqlBuilderOptions { AllowUnorderedPaging = true }).BuildSelect(DataQuery.For<GoldenOrder>().Take(5).Select(o => o.Id)).Sql,
			StringComparison.Ordinal);

	[Fact]
	public void CustomMembership_CreatesTheColumnsParameters()
	{
		SqlQueryResult result = new DataSqlBuilder(new FirstValueDialect())
			.BuildSelect(DataQuery.For<GoldenOrder>().Where(o => GoldenCasesStatuses.Contains(o.Stage)).Select(o => o.Id));

		Assert.EndsWith("WHERE t0.\"Stage\" = @p0", result.Sql, StringComparison.Ordinal);
		Assert.Equal("Active", Assert.Single(result.Parameters).Value);
	}

	private static readonly GoldenStatus[] GoldenCasesStatuses = [GoldenStatus.Active, GoldenStatus.Closed];

	private sealed class FetchOnlyDialect : SqlServerDialect
	{
		public override bool LimitBeforeColumns => false;
	}

	private sealed class FirstValueDialect : SqliteDialect
	{
		public override void WriteCollectionMembership(SqlWriter writer, SqlFragment column, SqlValueSet values, DataSqlBuilderOptions options)
		{
			ArgumentNullException.ThrowIfNull(writer);
			ArgumentNullException.ThrowIfNull(values);
			object? first = values.Values[0];
			writer.Write(column).Write(" = ").WriteParameter(name => values.CreateParameter(name, first));
		}
	}
}
