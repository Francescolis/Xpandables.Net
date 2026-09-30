using Microsoft.Extensions.DependencyInjection;

namespace System.Data.Tests;

/// <summary>
/// Covers <see cref="DataSqlBuilderOptions"/> defaults and the DI plumbing that carries them to the
/// singleton builders.
/// </summary>
public sealed class DataSqlBuilderOptionsTests
{
	[Fact]
	public void Defaults_Should_Preserve_Existing_Behaviour()
	{
		var options = new DataSqlBuilderOptions();

		Assert.Equal(NullSemantics.Relational, options.NullSemantics);
		Assert.True(options.UseCollectionParameters);
		Assert.Equal(200, options.CollectionParameterThreshold);
		Assert.Empty(options.TableTypeNames);
		Assert.Null(options.InClauseBatchSize);
	}

	[Fact]
	public void AddXDataSqlBuilderOptions_Should_Register_The_Builder_Factory()
	{
		var services = new ServiceCollection();

		_ = services.AddXDataSqlBuilderOptions();

		using ServiceProvider provider = services.BuildServiceProvider();
		Assert.NotNull(provider.GetService<IDataSqlBuilderFactory>());
	}

	[Fact]
	public void AddXDataSqlBuilderOptions_Should_Expose_Configured_Options_As_A_Singleton()
	{
		var services = new ServiceCollection();

		_ = services.AddXDataSqlBuilderOptions(options =>
		{
			options.NullSemantics = NullSemantics.CSharp;
			options.CollectionParameterThreshold = 42;
		});

		using ServiceProvider provider = services.BuildServiceProvider();
		var resolved = provider.GetRequiredService<DataSqlBuilderOptions>();

		Assert.Equal(NullSemantics.CSharp, resolved.NullSemantics);
		Assert.Equal(42, resolved.CollectionParameterThreshold);
	}

	[Fact]
	public void Registered_Options_Should_Reach_A_Container_Built_Builder()
	{
		var services = new ServiceCollection();
		_ = services.AddXDataSqlBuilderOptions(options => options.NullSemantics = NullSemantics.CSharp);
		_ = services.AddXDataMsSqlBuilder();

		using ServiceProvider provider = services.BuildServiceProvider();
		IDataSqlBuilder builder = provider.GetRequiredService<IDataSqlBuilder>();

		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => e.Category != "x")
			.Build();

		Assert.Contains("IS NULL", builder.BuildSelect(spec).Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Without_Registered_Options_A_Builder_Should_Use_Defaults()
	{
		var services = new ServiceCollection();
		_ = services.AddXDataMsSqlBuilder();

		using ServiceProvider provider = services.BuildServiceProvider();
		IDataSqlBuilder builder = provider.GetRequiredService<IDataSqlBuilder>();

		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => e.Category != "x")
			.Build();

		Assert.DoesNotContain("IS NULL", builder.BuildSelect(spec).Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Options_Should_Reach_Builders_Created_By_The_Factory()
	{
		var options = new DataSqlBuilderOptions { CollectionParameterThreshold = 2, ConfigureTableValuedParameter = static (_, _) => { } };
		options.TableTypeNames[typeof(int)] = "dbo.IntList";
		var factory = new DataSqlBuilderFactory(options);

		IDataSqlBuilder builder = factory.Create(SqlDialect.SqlServer);
		int[] ids = [1, 2, 3];
		DataQuery<PredicateEntity, PredicateEntity> spec = DataQuery.For<PredicateEntity>()
			.Where(e => ids.Contains(e.Id))
			.Build();

		Assert.Contains("SELECT * FROM @p0", builder.BuildSelect(spec).Sql, StringComparison.Ordinal);
	}

	[Fact]
	public void Factory_Should_Cache_Builders_Per_Instance()
	{
		var factory = new DataSqlBuilderFactory();

		Assert.Same(factory.Create(SqlDialect.SqlServer), factory.Create(SqlDialect.SqlServer));
	}
}
