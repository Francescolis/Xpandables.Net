using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

using System.Data.Tests.Support;

namespace System.Data.Tests;

[DataValue]
public readonly record struct CustomerKey(int Value);

[DataRecord]
[Table("Accounts")]
public sealed class Account
{
	[Key]
	public CustomerKey Id { get; set; }

	public string Name { get; set; } = "";

	public CustomerKey? Parent { get; set; }
}

[DataValue]
public readonly record struct Rank(int Value)
{
	public static bool operator >(Rank left, Rank right) => left.Value > right.Value;

	public static bool operator <(Rank left, Rank right) => left.Value < right.Value;
}

[DataRecord]
[Table("Ranked")]
public sealed class Ranked
{
	public int Id { get; set; }

	public Rank Level { get; set; }
}

/// <summary>A <c>[DataValue]</c> property is a column holding its primitive (System.Data review D3c).</summary>
public sealed class ValueObjectColumnTests
{
	private static readonly CustomerKey Key = new(5);
	private static readonly CustomerKey[] Keys = [new(1), new(2)];

	private static Task<SqliteDb> CreateAsync() =>
		SqliteDb.CreateAsync("CREATE TABLE Accounts (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Parent INTEGER NULL)");

	private static IDataQuery<Account, Account> ById(CustomerKey key) => DataQuery.For<Account>().Where(a => a.Id == key).Build();

	[Fact]
	public void Metadata_StoresThePrimitive()
	{
		DataColumnMetadata id = DataRecords.Get<Account>().Columns[0];

		Assert.Equal(typeof(int), id.ClrType);
		Assert.Equal(typeof(CustomerKey), id.ValueType);
		Assert.Equal(typeof(int?), DataRecords.Get<Account>().Columns[2].ClrType);
	}

	[Fact]
	public async Task ValueObjectKey_RoundTrip_Sqlite()
	{
		await using SqliteDb db = await CreateAsync();
		DataRepository<Account> accounts = db.Repository<Account>();

		await accounts.InsertAsync(new Account { Id = Key, Name = "a", Parent = new CustomerKey(1) });
		Account read = await accounts.QuerySingleAsync(ById(Key));
		Assert.Equal(Key, read.Id);
		Assert.Equal(new CustomerKey(1), read.Parent);

		read.Name = "b";
		await accounts.UpdateAsync(read);
		Assert.Equal("b", (await accounts.QuerySingleAsync(ById(Key))).Name);

		await accounts.DeleteAsync(read);
		Assert.Equal(0L, await accounts.CountAsync(ById(Key)));
	}

	[Fact]
	public void ValueObject_EveryRoad_BindsThePrimitive()
	{
		var builder = new LiteDataSqlBuilder();
		CustomerKey captured = new(7);
		CompiledDataQuery<Account, CustomerKey, Account> compiled =
			DataQuery.Compile<Account, CustomerKey, Account>(args => DataQuery.For<Account>().Where(a => a.Id == args.Value).Build());

		SqlQueryResult[] results =
		[
			builder.BuildSelect(DataQuery.For<Account>().Where(a => a.Id == Key).Select(a => a.Name)),
			builder.BuildSelect(DataQuery.For<Account>().Where(a => a.Id == captured).Select(a => a.Name)),
			builder.BuildSelect(DataQuery.For<Account>().Where(a => Keys.Contains(a.Id)).Select(a => a.Name)),
			builder.BuildSelect(DataQuery.For<Account>().Where(a => SqlFunctions.In(a.Id, Keys)).Select(a => a.Name)),
			builder.BuildSelect(DataQuery.For<Account>().Where(a => a.Id.Value == 5).Select(a => a.Name)),
			builder.BuildUpdate(ById(Key), DataUpdater.SetProperty<Account, CustomerKey?>(a => a.Parent, a => captured)),
			builder.BuildUpdateByKey(new Account { Id = Key, Name = "n", Parent = captured }),
			builder.BuildInsert(new Account { Id = Key, Name = "n", Parent = captured }),
			compiled.Bind(captured).BuildSelect(builder),
		];

		foreach (SqlQueryResult result in results)
		{
			Assert.All(
				result.Parameters.Where(parameter => parameter.Value is not string),
				parameter => Assert.IsType<int>(parameter.Value));
			Assert.NotEmpty(result.Parameters);
		}

		Assert.Contains("(t0.\"Id\" = @p0)", results[4].Sql, StringComparison.Ordinal);
	}

	[Fact]
	public async Task NullableValueObject_RoundTrip()
	{
		await using SqliteDb db = await CreateAsync();
		DataRepository<Account> accounts = db.Repository<Account>();

		await accounts.InsertAsync(new Account { Id = Key, Name = "a", Parent = null });

		Assert.Null((await accounts.QuerySingleAsync(ById(Key))).Parent);
		Assert.Equal(1L, await accounts.CountAsync(DataQuery.For<Account>().Where(a => a.Parent == null).Build()));
		Assert.Contains(
			"(t0.\"Parent\" IS NULL)",
			new LiteDataSqlBuilder().BuildSelect(DataQuery.For<Account>().Where(a => a.Parent == null).Select(a => a.Name)).Sql,
			StringComparison.Ordinal);
	}

	[Fact]
	public async Task ServerProjection_WrapsTheValue()
	{
		await using SqliteDb db = await CreateAsync();
		DataRepository<Account> accounts = db.Repository<Account>();
		await accounts.InsertAsync(new Account { Id = Key, Name = "a" });

		Assert.Equal(Key, await accounts.QuerySingleAsync(DataQuery.For<Account>().Select(a => a.Id)));
		Assert.Equal([Key], await accounts.QueryRawAsync<CustomerKey>("SELECT Id FROM Accounts").ToListAsync());
	}

	[Fact]
	public void OrderingOperator_Throws()
	{
		var threshold = new Rank(3);

		NotSupportedException exception = Assert.Throws<NotSupportedException>(() =>
			new LiteDataSqlBuilder().BuildSelect(DataQuery.For<Ranked>().Where(r => r.Level > threshold).Select(r => r.Id)));

		Assert.Contains(".Value", exception.Message, StringComparison.Ordinal);
		Assert.Contains("(t0.\"Level\" > @p0)", new LiteDataSqlBuilder().BuildSelect(DataQuery.For<Ranked>().Where(r => r.Level.Value > 3).Select(r => r.Id)).Sql, StringComparison.Ordinal);
	}
}
