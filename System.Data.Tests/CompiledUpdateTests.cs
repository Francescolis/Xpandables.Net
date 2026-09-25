using System.ComponentModel.DataAnnotations.Schema;
using System.Text;

namespace System.Data.Tests;

/// <summary>
/// A compiled query's UPDATE with constant values is translated once per set of updated properties; each execution
/// binds its own values.
/// </summary>
public sealed class CompiledUpdateTests
{
	private static readonly CompiledDataQuery<UpdatedRow, int, UpdatedRow> ById =
		DataQuery.Compile<UpdatedRow, int, UpdatedRow>(args => DataQuery.For<UpdatedRow>().Where(r => r.Id == args.Value).Build());

	[Fact]
	public void ConstantUpdatesOfOneShape_AreTranslatedOnce_AndBindTheirOwnValues()
	{
		var builder = new CountingBuilder();

		SqlQueryResult first = ById.Bind(1).BuildUpdate(builder, DataUpdater.For<UpdatedRow>().SetProperty(r => r.Name, "a").SetProperty(r => r.Amount, 1m));
		SqlQueryResult second = ById.Bind(2).BuildUpdate(builder, DataUpdater.For<UpdatedRow>().SetProperty(r => r.Name, "b").SetProperty(r => r.Amount, 2m));

		Assert.Equal(1, builder.UpdateBuilds);
		Assert.Equal(first.Sql, second.Sql);
		Assert.Equal(["a", 1m, 1], first.Parameters.Select(p => p.Value));
		Assert.Equal(["b", 2m, 2], second.Parameters.Select(p => p.Value));
	}

	[Fact]
	public void TheBoundValues_AreConvertedAsTheBuilderWould()
	{
		var builder = new CountingBuilder();

		_ = ById.Bind(1).BuildUpdate(builder, DataUpdater.For<UpdatedRow>().SetProperty(r => r.State, RowState.Open));
		SqlQueryResult cached = ById.Bind(1).BuildUpdate(builder, DataUpdater.For<UpdatedRow>().SetProperty(r => r.State, RowState.Closed));
		SqlQueryResult translated = new CountingBuilder().BuildUpdate(
			DataQuery.For<UpdatedRow>().Where(r => r.Id == 1).Build(),
			DataUpdater.For<UpdatedRow>().SetProperty(r => r.State, RowState.Closed));

		// A text column stores the enum's name.
		Assert.Equal("Closed", cached.Parameters[0].Value);
		Assert.Equal(translated.Parameters[0].Value, cached.Parameters[0].Value);
	}

	[Fact]
	public void AnotherSetOfProperties_GetsItsOwnStatement()
	{
		var builder = new CountingBuilder();

		SqlQueryResult name = ById.Bind(1).BuildUpdate(builder, DataUpdater.For<UpdatedRow>().SetProperty(r => r.Name, "a"));
		SqlQueryResult amount = ById.Bind(1).BuildUpdate(builder, DataUpdater.For<UpdatedRow>().SetProperty(r => r.Amount, 3m));

		Assert.Equal(2, builder.UpdateBuilds);
		Assert.Contains("[Name]", name.Sql, StringComparison.Ordinal);
		Assert.Contains("[Amount]", amount.Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void AComputedUpdate_IsTranslatedEveryTime()
	{
		var builder = new CountingBuilder();

		_ = ById.Bind(1).BuildUpdate(builder, DataUpdater.For<UpdatedRow>().SetProperty(r => r.Amount, r => r.Amount + 1));
		SqlQueryResult second = ById.Bind(1).BuildUpdate(builder, DataUpdater.For<UpdatedRow>().SetProperty(r => r.Amount, r => r.Amount + 2));

		Assert.Equal(2, builder.UpdateBuilds);
		Assert.Contains(2m, second.Parameters.Select(p => p.Value));
	}

	public enum RowState
	{
		Open,
		Closed,
	}

	public sealed class UpdatedRow
	{
		public int Id { get; set; }

		public string? Name { get; set; }

		public decimal Amount { get; set; }

		[Column(TypeName = "nvarchar(20)")]
		public RowState State { get; set; }
	}

	/// <summary>A T-SQL builder counting the UPDATE statements it translates.</summary>
	private sealed class CountingBuilder : DataSqlBuilderBase
	{
		public int UpdateBuilds { get; private set; }

		public override SqlDialect Dialect => SqlDialect.SqlServer;

		public override string ParameterPrefix => "@";

		protected override string LimitKeyword => "TOP";

		protected override bool LimitBeforeColumns => true;

		public override string QuoteIdentifier(string identifier) => $"[{identifier}]";

		public override SqlQueryResult BuildUpdate<TEntity>(IDataQuery<TEntity, TEntity> query, DataUpdater<TEntity> updater)
		{
			UpdateBuilds++;
			return base.BuildUpdate(query, updater);
		}

		protected override void AppendPaging(StringBuilder sql, string? skip, string? take)
		{
		}
	}
}
