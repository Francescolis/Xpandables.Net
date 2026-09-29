using System.Reflection;

namespace System.Data.Tests;

/// <summary>Reaches the internal members of <see cref="SqlWriter"/> the builder uses, the way <c>SelectorCacheTests</c> does.</summary>
internal static class Writers
{
	private const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;

	public static SqlWriter Create(SqlDialectDefinition? definition = null) => new(definition ?? SqlDialectDefinition.SqlServer);

	public static SqlFragment Defer(SqlWriter writer, Action<SqlWriter> render) =>
		(SqlFragment)typeof(SqlWriter).GetMethod("Defer", Internal)!.Invoke(writer, [render])!;

	public static SqlQueryResult Result(SqlWriter writer) =>
		(SqlQueryResult)typeof(SqlWriter).GetMethod("ToResult", Internal)!.Invoke(writer, null)!;

	public static long Appended() =>
		(long)typeof(SqlWriter).GetProperty("AppendedCharacters", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

	public static long DiscardVisits() =>
		(long)typeof(SqlWriter).GetProperty("DiscardVisits", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

	/// <summary>Returns an action that discards everything written after this point, text and parameters.</summary>
	public static Action MarkForDiscard(SqlWriter writer)
	{
		object mark = typeof(SqlWriter).GetProperty("Position", Internal)!.GetValue(writer)!;
		return () => typeof(SqlWriter).GetMethod("DiscardTo", Internal)!.Invoke(writer, [mark]);
	}

	public static SqlValueSet ValueSet(IReadOnlyList<object?> values, bool requireProviderBinding = false, string? tableTypeName = null) =>
		(SqlValueSet)Activator.CreateInstance(
			typeof(SqlValueSet),
			Internal,
			null,
			[values, typeof(int), tableTypeName, requireProviderBinding, (Func<string, object?, SqlParameter>)((name, value) => new SqlParameter { Name = name, Value = value })],
			null)!;
}

public sealed class SqlWriterTests
{
	[Fact]
	public void Write_AppendsInOrder()
	{
		SqlWriter writer = Writers.Create();

		writer.Write("a").Write('b').Write(12);

		Assert.Equal("ab12", writer.ToString());
	}

	[Fact]
	public void Fragment_RendersOnFirstWrite_AndCopiesAfter()
	{
		SqlWriter writer = Writers.Create();
		int renders = 0;
		SqlFragment fragment = Writers.Defer(writer, w =>
		{
			renders++;
			w.Write("x");
		});

		writer.Write(fragment).Write(' ').Write(fragment);

		Assert.Equal("x x", writer.ToString());
		Assert.Equal(1, renders);
	}

	[Fact]
	public void Fragment_ParametersAreAddedOnce()
	{
		SqlWriter writer = Writers.Create();
		SqlFragment fragment = Writers.Defer(writer, w => w.WriteParameter(name => new SqlParameter { Name = name, Value = 1 }));

		writer.Write(fragment).Write(" = ").Write(fragment);
		SqlQueryResult result = Writers.Result(writer);

		Assert.Equal("@p0 = @p0", result.Sql);
		Assert.Single(result.Parameters);
	}

	[Fact]
	public void WriteParameter_NamesInTextOrder()
	{
		SqlWriter writer = Writers.Create();

		writer.WriteParameter(name => new SqlParameter { Name = name }).Write(", ").WriteParameter(name => new SqlParameter { Name = name });

		Assert.Equal("@p0, @p1", writer.ToString());
		Assert.Throws<ArgumentException>(() => writer.WriteParameter(_ => new SqlParameter { Name = "other" }));
	}

	[Fact]
	public void Literal_Zero_IsLiteralZero()
	{
		SqlWriter writer = Writers.Create();

		Assert.True(writer.Literal("0").IsLiteralZero);
		Assert.False(writer.Literal("10").IsLiteralZero);
		Assert.False(Writers.Defer(writer, w => w.Write("0")).IsLiteralZero);
	}

	[Fact]
	public void PublicConstructor_AndLiteral()
	{
		var writer = new SqlWriter(SqlDialectDefinition.PostgreSql);

		writer.Write(writer.Literal("a"));

		Assert.Equal("a", writer.ToString());
	}

	[Fact]
	public void Discard_IsLinear()
	{
		SqlWriter writer = Writers.Create();
		long before = Writers.DiscardVisits();

		for (int i = 0; i < 10_000; i++)
		{
			Action discard = Writers.MarkForDiscard(writer);
			writer.Write(Writers.Defer(writer, w => w.Write("x")));
			discard();
		}

		Assert.InRange(Writers.DiscardVisits() - before, 0, 20_000);
		Assert.Equal(string.Empty, writer.ToString());
	}

	[Fact]
	public void ForeignFragment_Throws()
	{
		SqlWriter first = Writers.Create();
		SqlWriter second = Writers.Create();
		SqlFragment fragment = first.Literal("x");

		Assert.Throws<ArgumentException>(() => second.Write(fragment));
	}

	[Fact]
	public void WriteInLists_BatchesAndCopiesTheColumn()
	{
		SqlWriter batched = Writers.Create();
		batched.WriteInLists(batched.Literal("c"), Writers.ValueSet([1, 2, 3]), 2);

		SqlWriter single = Writers.Create();
		single.WriteInLists(single.Literal("c"), Writers.ValueSet([1, 2, 3]), 5);

		Assert.Equal("((c IN (@p0, @p1)) OR (c IN (@p2)))", batched.ToString());
		Assert.Equal("(c IN (@p0, @p1, @p2))", single.ToString());
	}

	[Fact]
	public void AppendedCharacters_CountsEveryAppend()
	{
		SqlWriter writer = Writers.Create();
		long before = Writers.Appended();

		writer.Write("abc");

		Assert.Equal(3, Writers.Appended() - before);
	}
}
