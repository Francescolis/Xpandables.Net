using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;

namespace System.Data.Tests;

[CollectionDefinition(nameof(SelectorCacheTests), DisableParallelization = true)]
public sealed class SelectorCacheCollection;

/// <summary>
/// Compiled selectors are shared by shape: the same selector rebuilt compiles once, and a shared delegate never shares
/// a constant or a captured value. Runs alone because the compile counter is process-wide.
/// </summary>
[Collection(nameof(SelectorCacheTests))]
public sealed class SelectorCacheTests
{
	private static readonly Type _compiler = typeof(DataSqlMapper).Assembly.GetType("System.Data.SelectorCompiler", throwOnError: true)!;

	private static int CompiledCount => (int)_compiler.GetProperty("CompiledCount", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

	private static int CachedCount => (int)_compiler.GetProperty("CachedCount", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

	private static long ShapeBuilds => (long)_compiler.GetProperty("ShapeBuilds", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

	private static class A
	{
		public static string Map(Note note) => $"A{note.Id}";
	}

	private static class B
	{
		public static string Map(Note note) => $"B{note.Id}";
	}

	private static string Tag(Note note, string suffix) => $"{note.Id}{suffix}";

	private static string CacheProbe(Note note) => note.Text;

	private static TResult MapFirst<TResult>(IDataQuery<Note, TResult> query) => MapFirst<Note, TResult>(query);

	private static TResult MapFirst<TData, TResult>(IDataQuery<TData, TResult> query)
		where TData : class
	{
		var table = new DataTable { Locale = Globalization.CultureInfo.InvariantCulture };
		table.Columns.Add("Id", typeof(int));
		table.Columns.Add("Text", typeof(string));
		table.Rows.Add(1, "t");
		using DbDataReader reader = table.CreateDataReader();
		Assert.True(reader.Read());
		return new DataSqlMapper().MapToResult(query, reader);
	}

	private static DataQuery<Note, string> Probe() => DataQuery.For<Note>().Select(n => CacheProbe(n));

	[Fact]
	public void SameShape_CompilesOnce()
	{
		int before = CompiledCount;
		Assert.Equal("t", MapFirst(Probe()));
		int afterFirst = CompiledCount;
		Assert.Equal(before + 1, afterFirst);

		Assert.Equal("t", MapFirst(Probe()));

		Assert.Equal(afterFirst, CompiledCount);
	}

	[Fact]
	public void SameShape_DifferentConstants_GiveTheirOwnResults()
	{
		Assert.Equal("1a", MapFirst(DataQuery.For<Note>().Select(n => Tag(n, "a"))));
		Assert.Equal("1b", MapFirst(DataQuery.For<Note>().Select(n => Tag(n, "b"))));
	}

	[Fact]
	public void SameShape_DifferentCapturedLocals_GiveTheirOwnResults()
	{
		List<string> results = [];
		foreach (string suffix in new[] { "x", "y" })
		{
			results.Add(MapFirst(DataQuery.For<Note>().Select(n => Tag(n, suffix))));
		}

		Assert.Equal(["1x", "1y"], results);
	}

	[Fact]
	public void DifferentStaticMethodsSameName_AreDifferentShapes()
	{
		Assert.Equal("A1", MapFirst(DataQuery.For<Note>().Select(n => A.Map(n))));
		Assert.Equal("B1", MapFirst(DataQuery.For<Note>().Select(n => B.Map(n))));
	}

	private static string Pack(string[] parts) => string.Join("|", parts);

	[Fact]
	public void NestedArraysOfDifferentLengths_AreDifferentShapes()
	{
		Assert.Equal("t,t|t", MapFirst(DataQuery.For<Note>().Select(n => Pack(new[] { string.Join(",", new[] { n.Text, n.Text }), n.Text }))));
		Assert.Equal("t|t|t", MapFirst(DataQuery.For<Note>().Select(n => Pack(new[] { string.Join(",", new[] { n.Text }), n.Text, n.Text }))));
	}

	[Fact]
	public void SwappedJoinParameters_AreDifferentShapes()
	{
		MethodInfo clientMulti = _compiler.GetMethod("ClientMulti", BindingFlags.Public | BindingFlags.Static)!;
		Expression<Func<Note, Note, string>> ordered = (a, b) => Tag(a, b.Text);
		Expression<Func<Note, Note, string>> swapped = (a, b) => Tag(b, a.Text);
		object?[] entities = [new Note { Id = 1, Text = "one" }, new Note { Id = 2, Text = "two" }];

		var first = (Func<object?[], object>)clientMulti.Invoke(null, [ordered])!;
		var second = (Func<object?[], object>)clientMulti.Invoke(null, [swapped])!;

		Assert.Equal("1two", first(entities));
		Assert.Equal("2one", second(entities));
	}

	[Fact]
	public void Cache_IsBounded()
	{
		ParameterExpression note = Expression.Parameter(typeof(Note), "n");
		MethodInfo tag = typeof(SelectorCacheTests).GetMethod(nameof(Tag), BindingFlags.NonPublic | BindingFlags.Static)!;
		MethodInfo concat = typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)])!;

		MethodInfo join = typeof(string).GetMethod(nameof(string.Join), [typeof(string), typeof(string[])])!;

		for (int i = 0; i < 1100; i++)
		{
			// A distinct shape per iteration: an array of (i % 32) elements under (i / 32) concatenations.
			Expression suffix = Expression.Call(join, Expression.Constant(""), Expression.NewArrayInit(typeof(string), Enumerable.Repeat<Expression>(Expression.Constant("s"), i % 32)));
			for (int j = 0; j < i / 32; j++)
			{
				suffix = Expression.Call(concat, suffix, Expression.Constant("s"));
			}

			Expression<Func<Note, string>> selector = Expression.Lambda<Func<Note, string>>(Expression.Call(tag, note, suffix), note);
			_ = MapFirst(DataQuery.For<Note>().Select(selector));
		}

		Assert.InRange(CachedCount, 1, 1024);
	}

	[Fact]
	public void ReusedSelector_IsNotRewalked()
	{
		DataQuery<Note, string> query = DataQuery.For<Note>().Select(n => Tag(n, "r"));
		Assert.Equal("1r", MapFirst(query));
		long before = ShapeBuilds;

		Assert.Equal("1r", MapFirst(query));

		Assert.Equal(before, ShapeBuilds);
	}

	[Fact]
	public void OtherParameterType_GetsItsOwnEntry()
	{
		MethodInfo toString = typeof(object).GetMethod(nameof(ToString))!;
		ParameterExpression first = Expression.Parameter(typeof(object), "o");
		ParameterExpression second = Expression.Parameter(typeof(object), "o");

		string note = MapFirst(DataQuery.For<Note>().Select(Expression.Lambda<Func<Note, string>>(Expression.Call(first, toString), first)));
		string copy = MapFirst(DataQuery.For<NoteCopy>().Select(Expression.Lambda<Func<NoteCopy, string>>(Expression.Call(second, toString), second)));

		Assert.EndsWith(nameof(Note), note, StringComparison.Ordinal);
		Assert.EndsWith(nameof(NoteCopy), copy, StringComparison.Ordinal);
	}
}

[DataRecord]
public sealed class NoteCopy
{
	public int Id { get; set; }

	public string Text { get; set; } = "";
}
