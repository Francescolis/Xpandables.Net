namespace System.Data.Tests;

[DataQueryArgs]
public sealed partial record NameFilter(string Name, string? Alias);

public sealed class HandFilter : IDataQueryArgs
{
	public string Name { get; init; } = "";

	public object?[] ReadSlots() => [Name];
}

[CollectionDefinition(nameof(CompiledSlotNullabilityTests), DisableParallelization = true)]
public sealed class CompiledSlotNullabilityCollection;

/// <summary>
/// The nullability of a compiled-query argument slot comes from the <c>[DataQueryArgs]</c> generator, not from
/// <c>NullabilityInfoContext</c>: the SQL is the same whether or not the application is trimmed (System.Data review D3b).
/// The switch it used to read is process-wide, so the class runs alone.
/// </summary>
[Collection(nameof(CompiledSlotNullabilityTests))]
public sealed class CompiledSlotNullabilityTests
{
	private const string NullabilitySwitch = "System.Reflection.NullabilityInfoContext.IsSupported";

	private static string NameFilterSql() =>
		DataQuery.Compile<GoldenOrder, NameFilter, int>(a => DataQuery.For<GoldenOrder>()
				.Where(o => o.Name == a.Name && o.Note == a.Alias)
				.Select(o => o.Id))
			.Bind(new NameFilter("n", null))
			.BuildSelect(new LiteDataSqlBuilder())
			.Sql;

	[Fact]
	public void GeneratedArgs_NonNullableReferenceSlot_IsPlain()
	{
		string sql = NameFilterSql();

		Assert.Contains("(t0.\"Name\" = @p0)", sql, StringComparison.Ordinal);
		Assert.Contains("((t0.\"Note\" = @p1) OR (t0.\"Note\" IS NULL AND @p1 IS NULL))", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void SameSql_WithNullabilityInfoContextOnAndOff()
	{
		bool hadSwitch = AppContext.TryGetSwitch(NullabilitySwitch, out bool original);
		try
		{
			AppContext.SetSwitch(NullabilitySwitch, false);
			string off = NameFilterSql();
			AppContext.SetSwitch(NullabilitySwitch, true);
			string on = NameFilterSql();

			Assert.Equal(on, off);
		}
		finally
		{
			AppContext.SetSwitch(NullabilitySwitch, !hadSwitch || original);
		}
	}

	[Fact]
	public void HandRegisteredReferenceSlot_IsTreatedAsNullable()
	{
		DataQueryArgs.Register(static () => new HandFilter(), "Name");

		string sql = DataQuery.Compile<GoldenOrder, HandFilter, int>(a => DataQuery.For<GoldenOrder>()
				.Where(o => o.Name == a.Name)
				.Select(o => o.Id))
			.Bind(new HandFilter { Name = "n" })
			.BuildSelect(new LiteDataSqlBuilder())
			.Sql;

		Assert.Contains("(t0.\"Name\" IS NULL AND @p0 IS NULL)", sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Register_NullabilityLengthMismatch_Throws() =>
		Assert.Throws<ArgumentException>(() => DataQueryArgs.Register(static () => new HandFilter(), ["Name"], [true, false]));
}
