using System.Linq.Expressions;

namespace System.Data.Tests;

internal sealed record GoldenCase(string Name, Func<IDataSqlBuilder, SqlQueryResult> Build, DataSqlBuilderOptions? Options = null);

internal static class GoldenCases
{
	private static readonly string Captured = "cap";
	private static readonly bool Yes = true;
	private static readonly bool No = false;
	private static readonly List<int> Ids = [1, 2, 3];
	private static readonly int[] IdArray = [4, 5];
	private static readonly List<int> NoIds = [];
	private static readonly List<int> FiveIds = [1, 2, 3, 4, 5];
	private static readonly List<int?> IdsWithNull = [1, null];
	private static readonly List<int?> OnlyNull = [null];
	private static readonly GoldenStatus[] Statuses = [GoldenStatus.Active, GoldenStatus.Closed];
	private static readonly string[] EmptyAndX = ["", "x"];
	private static readonly DateTime Day = new(2024, 1, 1);

	private static readonly OrderKey Key = new(9);
	private static readonly OrderKey[] Keys = [new(1), new(2)];
	private static readonly ValueOrder ValueRow = new() { Id = new OrderKey(9), Parent = new OrderKey(1), Name = "v" };

	internal static string Shout(string value) => value.ToUpperInvariant();

	private static readonly GoldenOrder Order = new()
	{
		Id = 7, Name = "bolt", Note = null, Quantity = 3, Price = 12.5m, Ratio = 0.25, Active = true, Archived = false,
		Created = new DateTime(2024, 5, 6, 7, 8, 9), Shipped = null, Status = GoldenStatus.Active, Stage = GoldenStatus.Closed,
		Review = null, Phase = GoldenStatus.Draft, Flags = GoldenFlags.A | GoldenFlags.C, CustomerId = 2, ParentId = null, Version = 4,
	};

	private static readonly GoldenOrder Second = new()
	{
		Id = 8, Name = "nut", Note = "n", Quantity = 1, Price = 1m, Ratio = 1, Active = false, Created = new DateTime(2024, 5, 7),
		Status = GoldenStatus.Draft, Stage = GoldenStatus.Draft, CustomerId = 3, Version = 1,
	};

	private static GoldenCase Where(string name, Expression<Func<GoldenOrder, bool>> predicate, DataSqlBuilderOptions? options = null) =>
		new(name, b => b.BuildSelect(DataQuery.For<GoldenOrder>().Where(predicate).Select(o => o.Id)), options);

	private static GoldenCase Select<TResult>(string name, IDataQuery<GoldenOrder, TResult> query, DataSqlBuilderOptions? options = null) =>
		new(name, b => b.BuildSelect(query), options);

	private static DataSqlBuilderOptions CSharpNulls() => new() { NullSemantics = NullSemantics.CSharp };

	private static DataSqlBuilderOptions Unordered() => new() { AllowUnorderedPaging = true };

	public static IReadOnlyList<GoldenCase> All { get; } =
	[
		// Statement shapes
		Select("select.identity", DataQuery.For<GoldenOrder>().Build()),
		Select("select.anonymous", DataQuery.For<GoldenOrder>().Select(o => new { o.Id, o.Name, Total = o.Price * o.Quantity })),
		Select("select.memberinit", DataQuery.For<GoldenOrder>().Select(o => new GoldenLine { Id = o.Id, Amount = o.Price })),
		Select("select.client", DataQuery.For<GoldenOrder>().Select(o => Shout(o.Name))),
		Select("select.distinct", DataQuery.For<GoldenOrder>().Distinct().Select(o => o.Status)),
		Select("join.inner", DataQuery.For<GoldenOrder>().InnerJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id).Select<GoldenCustomer, GoldenPair>((o, c) => new GoldenPair(o.Id, c.Name))),
		Select("join.left.alias", DataQuery.For<GoldenOrder>().LeftJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id, "cu").Where<GoldenCustomer>((o, c) => c.City != null).Select<GoldenCustomer, GoldenPair>((o, c) => new GoldenPair(o.Id, c.City))),
		Select("join.right", DataQuery.For<GoldenOrder>().RightJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id).Select(o => o.Id)),
		Select("join.full", DataQuery.For<GoldenOrder>().FullJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id).Select(o => o.Id)),
		Select("join.cross", DataQuery.For<GoldenOrder>().CrossJoin<GoldenCustomer>().Select<GoldenCustomer, GoldenPair>((o, c) => new GoldenPair(o.Id, c.Name))),
		Select("join.self", DataQuery.For<GoldenOrder>().InnerJoin<GoldenOrder>((o, p) => o.ParentId == p.Id, "parent").Select<GoldenOrder, GoldenPair>((o, p) => new GoldenPair(o.Id, p.Name))),
		Select("join.two", DataQuery.For<GoldenOrder>().InnerJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id).InnerJoin<GoldenLine>((o, l) => l.OrderId == o.Id).Where<GoldenCustomer, GoldenLine>((o, c, l) => c.City == "Paris" && l.Amount > 10m).Select(o => o.Id)),
		Select("groupby.having", DataQuery.For<GoldenOrder>().GroupBy(o => o.Status).Having(o => SqlFunctions.Count() > 1).Select(o => new { o.Status, Count = SqlFunctions.Count(), Total = SqlFunctions.Sum(o.Price) })),
		Select("groupby.anonymous", DataQuery.For<GoldenOrder>().GroupBy(o => new { o.Status, o.CustomerId }).Select(o => new { o.Status, o.CustomerId, Max = SqlFunctions.Max(o.Price), Min = SqlFunctions.Min(o.Price), Avg = SqlFunctions.Avg(o.Price), Names = SqlFunctions.CountDistinct(o.Name), Notes = SqlFunctions.Count(o.Note) })),
		Select("orderby", DataQuery.For<GoldenOrder>().OrderBy(o => o.Name).ThenByDescending(o => o.Created).Select(o => o.Id)),
		Select("orderby.joined", DataQuery.For<GoldenOrder>().InnerJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id).OrderBy<GoldenCustomer, string>((o, c) => c.Name).Select(o => o.Id)),
		Select("top", DataQuery.For<GoldenOrder>().Top(10).Select(o => o.Id)),
		Select("take", DataQuery.For<GoldenOrder>().Take(5).Select(o => o.Id), Unordered()),
		Select("skip", DataQuery.For<GoldenOrder>().Skip(20).Select(o => o.Id), Unordered()),
		Select("skip.take.ordered", DataQuery.For<GoldenOrder>().OrderBy(o => o.Id).Skip(20).Take(10).Select(o => o.Id)),
		Select("page", DataQuery.For<GoldenOrder>().OrderBy(o => o.Id).Page(2, 25).Select(o => o.Id)),
		Select("page.zero.unordered", DataQuery.For<GoldenOrder>().Page(0, 10).Select(o => o.Id), Unordered()),
		new("limit", b => b.BuildSelect(DataQuery.For<GoldenOrder>().Take(10).Select(o => o.Id), 3), Unordered()),
		new("exists", b => b.BuildExists(DataQuery.For<GoldenOrder>().Where(o => o.Active).Build())),
		new("exists.ordered.paged", b => b.BuildExists(DataQuery.For<GoldenOrder>().OrderBy(o => o.Id).Take(1).Build())),
		new("count", b => b.BuildCount(DataQuery.For<GoldenOrder>().Where(o => o.Quantity > 2).Build())),
		new("count.distinct", b => b.BuildCount(DataQuery.For<GoldenOrder>().Distinct().Select(o => new { o.Status, o.Name }))),
		new("count.groupby", b => b.BuildCount(DataQuery.For<GoldenOrder>().GroupBy(o => o.Status).Select(o => o.Status))),
		Select("source.table", DataQuery.For<GoldenOrder>(DataQuerySource.Table("vw_orders", "rpt")).Where(o => o.Active).Select(o => o.Id)),
		Select("source.raw", DataQuery.For<GoldenOrder>(DataQuerySource.Raw($"SELECT * FROM Orders WHERE Quantity > {3}")).Select(o => o.Id)),
		Select("source.subquery", DataQuery.For<GoldenOrder>(DataQuerySource.Subquery(DataQuery.For<GoldenOrder>().Where(o => o.Quantity > 5).Build())).Where(o => o.Price > 1m).Select(o => o.Id)),

		// Comparisons, nulls, booleans, logic
		Where("eq.int", o => o.Quantity == 3),
		Where("ne.string", o => o.Name != "x"),
		Where("lt.decimal", o => o.Price < 10m),
		Where("ge.datetime", o => o.Created >= new DateTime(2024, 1, 1)),
		Where("eq.null", o => o.Note == null),
		Where("ne.null", o => o.Note != null),
		Where("null.left", o => null == o.Note),
		Where("hasvalue", o => o.Shipped.HasValue),
		Where("not.hasvalue", o => !o.ParentId.HasValue),
		Where("bool.column", o => o.Active),
		Where("bool.not", o => !o.Active),
		Where("bool.eq.true", o => o.Active == true),
		Where("bool.ne.false", o => o.Active != false),
		Where("bool.nullable.value", o => o.Archived!.Value),
		Where("bool.nullable.getvalueordefault", o => o.Archived.GetValueOrDefault()),
		Where("bool.nullable.cast", o => (bool)o.Archived!),
		Where("and.or", o => o.Active && (o.Quantity > 1 || o.Name == "a")),
		Where("and.const.true", o => o.Active && Yes),
		Where("and.const.false", o => o.Active && No),
		Where("or.const.true", o => o.Active || Yes),
		Where("not.composite", o => !(o.Active && o.Quantity > 1)),
		Where("and.nonshort", o => o.Active & (o.Quantity > 1)),
		Where("xor.bool", o => o.Active ^ (o.Quantity > 1)),
		Where("coalesce", o => (o.Note ?? "none") == "x"),
		Where("conditional", o => (o.Quantity > 5 ? o.Price : 0m) > 1m),
		Where("arith", o => o.Quantity * 2 + 1 - o.Quantity / 3 > 4),
		Where("modulo", o => o.Quantity % 2 == 0),
		Where("negate", o => -o.Quantity < 0),
		Where("flags.and", o => (o.Flags & GoldenFlags.A) == GoldenFlags.A),
		Where("flags.or", o => (o.Flags | GoldenFlags.B) != GoldenFlags.None),
		Where("xor.int", o => (o.Quantity ^ 3) > 0),
		Where("equals.method", o => o.Quantity.Equals(3)),
		Where("getvalueordefault.arg", o => o.ParentId.GetValueOrDefault(7) == 7),
		Where("nullable.value.arith", o => o.ParentId!.Value + 1 > 2),
		Where("captured", o => o.Name == Captured),
		Where("semantics.relational.ne", o => o.Note != "x"),
		Where("semantics.relational.columns", o => o.Note == o.Name),
		Where("semantics.csharp.ne", o => o.Note != "x", CSharpNulls()),
		Where("semantics.csharp.eq.columns", o => o.Note == o.Name, CSharpNulls()),
		Where("semantics.csharp.ne.onenullable", o => o.ParentId != o.CustomerId, CSharpNulls()),
		Where("semantics.csharp.ne.bothnullable", o => o.ParentId != o.Rank, CSharpNulls()),
		Where("semantics.csharp.eq.bothnullable", o => o.ParentId == o.Rank, CSharpNulls()),

		// Enums
		Where("enum.eq", o => o.Status == GoldenStatus.Active),
		Where("enum.text.eq", o => o.Stage == GoldenStatus.Closed),
		Where("enum.name", o => o.Status.ToString() == "Active"),
		Where("enum.name.invalid", o => o.Status.ToString() == "Nope"),
		Where("enum.name.ne", o => o.Status.ToString() != "Active"),
		Where("enum.name.nullable.eq", o => o.Review.ToString() == "Active"),
		Where("enum.name.nullable.ne", o => o.Review.ToString() != "Active"),
		Where("enum.name.nullable.empty", o => o.Review.ToString() == ""),
		Where("enum.name.nullable.notempty", o => o.Review.ToString() != ""),
		Where("enum.name.nullable.text.ne", o => o.Phase.ToString() != "Active"),
		Where("enum.name.nullable.csharp.eq", o => o.Review.ToString() == "Active", CSharpNulls()),
		Where("enum.name.nullable.csharp.ne", o => o.Review.ToString() != "Active", CSharpNulls()),
		Where("enum.name.nullable.csharp.empty", o => o.Review.ToString() == "", CSharpNulls()),
		Where("enum.name.nullable.csharp.notempty", o => o.Review.ToString() != "", CSharpNulls()),
		Where("enum.name.nullable.text.csharp.ne", o => o.Phase.ToString() != "Active", CSharpNulls()),
		Where("enum.text.tostring", o => o.Stage.ToString().StartsWith("Cl")),
		Where("enum.numeric.tostring", o => o.Status.ToString().StartsWith("A")),

		// Strings
		Where("string.contains", o => o.Name.Contains("a_b%")),
		Where("string.contains.ci", o => o.Name.Contains("ab", StringComparison.OrdinalIgnoreCase)),
		Where("string.contains.ordinal", o => o.Name.Contains("ab", StringComparison.Ordinal)),
		Where("string.contains.empty", o => o.Name.Contains("")),
		Where("string.contains.empty.ci", o => o.Name.Contains("", StringComparison.OrdinalIgnoreCase)),
		Where("string.startswith", o => o.Name.StartsWith("ab")),
		Where("string.startswith.ci", o => o.Name.StartsWith("ab", StringComparison.OrdinalIgnoreCase)),
		Where("string.startswith.empty", o => o.Name.StartsWith("")),
		Where("string.endswith", o => o.Name.EndsWith("ab")),
		Where("string.endswith.ci", o => o.Name.EndsWith("ab", StringComparison.OrdinalIgnoreCase)),
		Where("string.endswith.empty", o => o.Name.EndsWith("")),
		Where("string.equals", o => o.Name.Equals("x")),
		Where("string.equals.static.ci", o => string.Equals(o.Name, "x", StringComparison.OrdinalIgnoreCase)),
		Where("string.equals.null", o => string.Equals(o.Note, null)),
		Where("string.equals.empty", o => string.Equals(o.Name, "")),
		Where("string.empty.eq", o => o.Name == ""),
		Where("string.empty.ne", o => o.Note != ""),
		Where("string.empty.captured", o => o.Name == string.Empty),
		Where("string.tolower", o => o.Name.ToLower() == "x"),
		Where("string.toupper", o => o.Name.ToUpperInvariant() == "X"),
		Where("string.trim", o => o.Name.Trim() == "x"),
		Where("string.trimstart", o => o.Name.TrimStart() == "x"),
		Where("string.trimend", o => o.Name.TrimEnd() == "x"),
		Where("string.trim.char", o => o.Name.Trim('x') == "a"),
		Where("string.trim.chars", o => o.Name.Trim('x', 'y') == "a"),
		Where("string.trimstart.char", o => o.Name.TrimStart('0') == "1"),
		Where("string.trimend.char", o => o.Name.TrimEnd('.') == "a"),
		Where("string.substring.1", o => o.Name.Substring(2) == "x"),
		Where("string.substring.2", o => o.Name.Substring(1, 3) == "abc"),
		Where("string.replace", o => o.Name.Replace("a", "b") == "x"),
		Where("string.indexof", o => o.Name.IndexOf("a") > 0),
		Where("string.indexof.ci", o => o.Name.IndexOf("a", StringComparison.OrdinalIgnoreCase) >= 0),
		Where("string.indexof.start", o => o.Name.IndexOf("a", 2) > 0),
		Where("string.concat.plus", o => o.Name + o.Note == "x"),
		Where("string.concat.three", o => string.Concat(o.Name, "-", o.Note) == "a-b"),
		Where("string.concat.interpolated", o => $"{o.Name}:{o.Quantity}" == "a:1"),
		Where("string.concat.decimal", o => o.Name + o.Price == "x"),
		Where("string.length", o => o.Name.Length > 3),
		Where("string.length.zero", o => o.Name.Length == 0),
		Where("string.indexof.empty", o => o.Name.IndexOf("") == 0),
		Where("string.reversed.contains", o => "abc".Contains(o.Name)),
		Where("string.isnullorempty", o => string.IsNullOrEmpty(o.Note)),
		Where("string.isnullorwhitespace", o => string.IsNullOrWhiteSpace(o.Note)),

		// Dates
		Where("date.year", o => o.Created.Year == 2024),
		Where("date.month", o => o.Created.Month == 5),
		Where("date.day", o => o.Created.Day == 6),
		Where("date.hour", o => o.Created.Hour == 7),
		Where("date.minute", o => o.Created.Minute == 8),
		Where("date.second", o => o.Created.Second == 9),
		Where("date.millisecond", o => o.Created.Millisecond == 10),
		Where("date.dayofyear", o => o.Created.DayOfYear == 127),
		Where("date.dayofweek", o => o.Created.DayOfWeek == DayOfWeek.Monday),
		Where("date.date", o => o.Created.Date == Day),
		Where("date.nullable.year", o => o.Shipped!.Value.Year == 2024),
		Where("date.adddays", o => o.Created.AddDays(7) > Day),
		Where("date.addmonths", o => o.Created.AddMonths(-1) > Day),
		Where("date.addyears", o => o.Created.AddYears(1) > Day),
		Where("date.addhours", o => o.Created.AddHours(2) > Day),
		Where("date.addminutes", o => o.Created.AddMinutes(3) > Day),
		Where("date.addseconds", o => o.Created.AddSeconds(4) > Day),
		Where("date.addmilliseconds", o => o.Created.AddMilliseconds(5) > Day),

		// Math
		Where("math.abs", o => Math.Abs(o.Quantity) > 1),
		Where("math.ceiling", o => Math.Ceiling(o.Price) > 1m),
		Where("math.floor", o => Math.Floor(o.Ratio) > 1),
		Where("math.round", o => Math.Round(o.Price, MidpointRounding.AwayFromZero) > 1m),
		Where("math.round.digits", o => Math.Round(o.Price, 2, MidpointRounding.AwayFromZero) > 1m),
		Where("math.round.even", o => Math.Round(o.Price) > 1m),
		Where("math.sqrt", o => Math.Sqrt(o.Ratio) > 1),
		Where("math.pow", o => Math.Pow(o.Ratio, 2) > 1),
		Where("math.exp", o => Math.Exp(o.Ratio) > 1),
		Where("math.log", o => Math.Log(o.Ratio) > 1),
		Where("math.log10", o => Math.Log10(o.Ratio) > 1),
		Where("math.sign", o => Math.Sign(o.Quantity) > 0),

		// Sets and SqlFunctions markers
		Where("set.list", o => Ids.Contains(o.Id)),
		Where("set.array", o => IdArray.Contains(o.Id)),
		Where("set.empty", o => NoIds.Contains(o.Id)),
		Where("set.withnull", o => IdsWithNull.Contains(o.ParentId)),
		Where("set.onlynull", o => OnlyNull.Contains(o.ParentId)),
		Where("set.emptystring", o => EmptyAndX.Contains(o.Name)),
		Where("set.not", o => !Ids.Contains(o.Id)),
		Where("set.batched", o => FiveIds.Contains(o.Id), new DataSqlBuilderOptions { InClauseBatchSize = 2 }),
		Where("set.collectionparameter", o => FiveIds.Contains(o.Id), TableTypes()),
		Where("set.enum", o => Statuses.Contains(o.Status)),
		Where("set.enum.text", o => Statuses.Contains(o.Stage)),
		Where("set.and.empty", o => o.Quantity == 5 && NoIds.Contains(o.Id)),
		Where("sql.in", o => SqlFunctions.In(o.Id, Ids)),
		Where("sql.intable", o => SqlFunctions.InTable(o.Id, Ids, "dbo.IntList"), new DataSqlBuilderOptions { ConfigureTableValuedParameter = static (_, _) => { } }),
		Where("sql.inarray", o => SqlFunctions.InArray(o.Id, Ids)),
		Where("sql.like", o => SqlFunctions.Like(o.Name, "a%")),
		Where("sql.like.escape", o => SqlFunctions.Like(o.Name, "a!%%", "!")),
		Where("sql.like.escape.quote", o => SqlFunctions.Like(o.Name, "a'%", "'")),
		Where("sql.notlike", o => SqlFunctions.NotLike(o.Name, "%z")),
		Where("sql.between", o => SqlFunctions.Between(o.Price, 1m, 5m)),
		Where("sql.exists", o => SqlFunctions.Exists("SELECT 1 FROM Lines l WHERE l.OrderId = 1")),

		// Compiled queries
		new("compiled.where.take", b => DataQuery.Compile<GoldenOrder, int, int, GoldenOrder>(a => DataQuery.For<GoldenOrder>().Where(o => o.Quantity > a.Value1).OrderBy(o => o.Id).Take(a.Value2).Build()).Bind(5, 10).BuildSelect(b)),
		new("compiled.page", b => DataQuery.Compile<GoldenOrder, int, int, int>(a => DataQuery.For<GoldenOrder>().OrderBy(o => o.Id).Page(a.Value1, a.Value2).Select(o => o.Id)).Bind(2, 20).BuildSelect(b)),
		new("compiled.skip.take", b => DataQuery.Compile<GoldenOrder, int, int, int>(a => DataQuery.For<GoldenOrder>().OrderBy(o => o.Id).Skip(a.Value1).Take(a.Value2).Select(o => o.Id)).Bind(40, 20).BuildSelect(b)),
		new("compiled.top", b => DataQuery.Compile<GoldenOrder, int, int>(a => DataQuery.For<GoldenOrder>().Top(a.Value).Select(o => o.Id)).Bind(3).BuildSelect(b)),
		new("compiled.nullable.string", b => DataQuery.Compile<GoldenOrder, string?, int>(a => DataQuery.For<GoldenOrder>().Where(o => o.Note == a.Value).Select(o => o.Id)).Bind(null).BuildSelect(b)),
		new("compiled.contains", b => DataQuery.Compile<GoldenOrder, string, int>(a => DataQuery.For<GoldenOrder>().Where(o => o.Name.Contains(a.Value)).Select(o => o.Id)).Bind("x_").BuildSelect(b)),
		new("compiled.enum.text", b => DataQuery.Compile<GoldenOrder, GoldenStatus, int>(a => DataQuery.For<GoldenOrder>().Where(o => o.Stage == a.Value).Select(o => o.Id)).Bind(GoldenStatus.Closed).BuildSelect(b)),
		new("compiled.bool", b => DataQuery.Compile<GoldenOrder, bool, int>(a => DataQuery.For<GoldenOrder>().Where(o => a.Value).Select(o => o.Id)).Bind(true).BuildSelect(b)),

		// Writes
		new("insert", b => b.BuildInsert(Order)),
		new("insert.identity", b => b.BuildInsertWithIdentity<GoldenOrder, int>(Order)),
		new("insert.batch", b => b.BuildInsertBatch([Order, Second])),
		new("update", b => b.BuildUpdate(DataQuery.For<GoldenOrder>().Where(o => o.Id == 1).Build(), DataUpdater.For<GoldenOrder>().SetProperty(o => o.Name, "x").SetProperty(o => o.Quantity, o => o.Quantity + 1))),
		new("update.source", b => b.BuildUpdate(DataQuery.For<GoldenOrder>(DataQuerySource.Table("t")).Build(), DataUpdater.For<GoldenOrder>().SetProperty(o => o.Name, "x"))),
		new("delete", b => b.BuildDelete(DataQuery.For<GoldenOrder>().Where(o => o.Quantity == 0).Build())),
		new("delete.all", b => b.BuildDelete(DataQuery.For<GoldenOrder>().Build())),
		new("delete.take", b => b.BuildDelete(DataQuery.For<GoldenOrder>().OrderBy(o => o.Created).Take(10).Build())),
		new("delete.join", b => b.BuildDelete(DataQuery.For<GoldenOrder>().InnerJoin<GoldenCustomer>((o, c) => o.CustomerId == c.Id).Where(o => o.Quantity == 0).Build())),
		new("delete.distinct", b => b.BuildDelete(DataQuery.For<GoldenOrder>().Distinct().Build())),
		new("update.top", b => b.BuildUpdate(DataQuery.For<GoldenOrder>().Top(1).Build(), DataUpdater.For<GoldenOrder>().SetProperty(o => o.Name, "x"))),
		new("update.bykey", b => b.BuildUpdateByKey(Order)),
		new("delete.bykey", b => b.BuildDeleteByKey(Order)),

		// Data values
		new("value.eq", b => b.BuildSelect(DataQuery.For<ValueOrder>().Where(v => v.Id == Key).Select(v => v.Name))),
		new("value.contains", b => b.BuildSelect(DataQuery.For<ValueOrder>().Where(v => Keys.Contains(v.Id)).Select(v => v.Name))),
		new("value.member", b => b.BuildSelect(DataQuery.For<ValueOrder>().Where(v => v.Id.Value > 3).Select(v => v.Name))),
		new("value.nullable.null", b => b.BuildSelect(DataQuery.For<ValueOrder>().Where(v => v.Parent == null).Select(v => v.Name))),
		new("value.insert", b => b.BuildInsert(ValueRow)),
		new("value.update.bykey", b => b.BuildUpdateByKey(ValueRow)),
	];

	private static DataSqlBuilderOptions TableTypes()
	{
		var options = new DataSqlBuilderOptions { CollectionParameterThreshold = 3, ConfigureTableValuedParameter = static (_, _) => { } };
		options.TableTypeNames[typeof(int)] = "dbo.IntList";
		return options;
	}
}
