using Microsoft.Extensions.DependencyInjection;

using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>The repositories this assembly declares are registered by generated code, not by scanning.</summary>
public sealed class DataRepositoryRegistrationTests
{
	[Fact]
	public async Task GeneratedRegistration_ResolvesTheRepository()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlite(database.ConnectionString));
		services.AddXDataRepositoriesGenerated();
		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();

		Assert.IsType<DataScopeEdgeCaseTests.NoteRepository>(scope.ServiceProvider.GetRequiredService<DataScopeEdgeCaseTests.INoteRepository>());
	}
}
