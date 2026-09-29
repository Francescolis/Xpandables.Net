using Microsoft.Data.Sqlite;

namespace System.Data.Tests;

public readonly record struct TestId(Guid Value);

public readonly record struct TwiceId(int Value);

/// <summary>Converts to <see cref="int"/> implicitly but is not a registered data value.</summary>
public readonly record struct Unregistered(int Value)
{
	public static implicit operator int(Unregistered value) => value.Value;
}

/// <summary>Value objects are converted through the <see cref="DataValues"/> registry, never by reflection (System.Data review D3c).</summary>
public sealed class DataValuesTests
{
	private static readonly Guid G = Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7");

	static DataValuesTests()
	{
		DataValues.Register<TestId, Guid>(static value => value.Value, static primitive => new TestId(primitive));
		DataValues.Register<TwiceId, int>(static value => value.Value, static primitive => new TwiceId(primitive));
		DataValues.Register<TwiceId, int>(static value => value.Value + 1, static primitive => new TwiceId(primitive + 1));
	}

	[Fact]
	public void IsRegistered()
	{
		Assert.True(DataValues.IsRegistered(typeof(TestId)));
		Assert.True(DataValues.IsRegistered(typeof(TestId?)));
		Assert.False(DataValues.IsRegistered(typeof(Unregistered)));
		Assert.False(DataValues.IsRegistered(typeof(int)));
	}

	[Fact]
	public void Register_Twice_KeepsTheFirst() => Assert.Equal(5, Bound(new TwiceId(5)));

	[Fact]
	public void Converter_WrapsRegisteredValues()
	{
		using var connection = new SqliteConnection("Data Source=:memory:");
		connection.Open();
		using SqliteCommand command = connection.CreateCommand();
		command.CommandText = $"SELECT '{G}', NULL";
		using SqliteDataReader reader = command.ExecuteReader();
		Assert.True(reader.Read());

		Assert.Equal(new TestId(G), DataRecordValue.Read<TestId>(reader, 0));
		Assert.Null(DataRecordValue.Read<TestId?>(reader, 1));
		Assert.Equal(new TestId(G), DataRecordValue.ReadObject(reader, 0, typeof(TestId)));
	}

	[Fact]
	public void Binder_UnwrapsRegisteredValues() => Assert.Equal(G, Bound(new TestId(G)));

	[Fact]
	public void Binder_PassesUnknownWrappersThrough() => Assert.Equal(new Unregistered(3), Bound(new Unregistered(3)));

	[Fact]
	public void Builder_UnwrapsSourceValues()
	{
		SqlQueryResult result = new LiteDataSqlBuilder().BuildSelect(
			DataQuery.For<GoldenOrder>(DataQuerySource.Raw($"SELECT * FROM Orders WHERE Note = {new TestId(G)}")).Select(o => o.Id));

		Assert.Equal(G, Assert.Single(result.Parameters).Value);
	}

	private static object? Bound(object value)
	{
		var result = new SqlQueryResult("SELECT @p0", [new SqlParameter { Name = "p0", Value = value }]);
		using var command = new SqliteCommand();
		result.ApplyParameters(command, SqlDialect.SQLite);
		return command.Parameters[0].Value;
	}
}
