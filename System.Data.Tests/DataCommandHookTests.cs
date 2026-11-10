/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Data.Common;

namespace System.Data.Tests;

/// <summary>The command hook of a scope (<c>DataBuilder.ConfigureCommands</c>): every command it creates goes through it once.</summary>
public sealed class DataCommandHookTests
{
	// Each command the hook saw, with the transaction it had at that moment.
	private readonly List<(DbCommand Command, DbTransaction? Transaction)> _configured = [];

	private void Record(DbCommand command) => _configured.Add((command, command.Transaction));

	private static DataRepository<RepoEntity> Repository(IDataConnectionScope scope) =>
		new(scope, new DataSqlServiceAccessor(new MsDataSqlBuilder(), new DataSqlMapper()));

	[Fact]
	public async Task BuilderQuery_ConfiguresItsCommandOnce()
	{
		var connection = new FakeRepoConnection();
		using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer, new DataConnectionScopeOptions { ConfigureCommand = Record });

		_ = await Repository(scope).QueryAsync(DataQuery.For<RepoEntity>().Build()).ToListAsync();

		Assert.Same(Assert.Single(connection.CreatedCommands), Assert.Single(_configured).Command);
	}

	[Fact]
	public async Task RawCommand_ConfiguresItsCommandOnce_InItsTransaction()
	{
		var connection = new FakeRepoConnection();
		using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer, new DataConnectionScopeOptions { ConfigureCommand = Record });
		using IDataTransaction transaction = scope.BeginTransaction();

		_ = await Repository(scope).ExecuteAsync(DataCommand.Text("UPDATE Notes SET Text = 'a'"));

		(DbCommand command, DbTransaction? seen) = Assert.Single(_configured);
		Assert.Same(Assert.Single(connection.CreatedCommands), command);
		Assert.Same(((DataTransaction)transaction).DbTransaction, seen);
	}

	[Fact]
	public void CreateCommand_ConfiguresItOnce()
	{
		var connection = new FakeRepoConnection();
		using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer, new DataConnectionScopeOptions { ConfigureCommand = Record });

		using DbCommand command = scope.CreateCommand();

		Assert.Same(command, Assert.Single(_configured).Command);
		Assert.Null(_configured[0].Transaction);
	}

	[Fact]
	public void WaitingSavepoints_TheirCommandIsConfiguredToo_BothInTheTransaction()
	{
		var connection = new FakeRepoConnection();
		using var scope = new DataConnectionScope(connection, SqlDialect.PostgreSql, new DataConnectionScopeOptions { ConfigureCommand = Record });
		using IDataTransaction transaction = scope.BeginTransaction();
		IDataTransaction savepoint = scope.BeginSavepoint("sp");

		using DbCommand command = scope.CreateCommand();
		savepoint.Commit();

		Assert.Equal(2, _configured.Count);
		Assert.Equal("SAVEPOINT sp; ", _configured[0].Command.CommandText);
		Assert.Same(command, _configured[1].Command);
		Assert.Equal(connection.CreatedCommands, _configured.Select(c => (FakeRepoCommand)c.Command));
		DbTransaction expected = ((DataTransaction)transaction).DbTransaction;
		Assert.All(_configured, c => Assert.Same(expected, c.Transaction));
	}

	[Fact]
	public async Task ThrowingHook_Surfaces_AndTheCommandIsDisposed()
	{
		var failure = new InvalidOperationException("hook");
		var connection = new FakeRepoConnection();
		using var scope = new DataConnectionScope(connection, SqlDialect.SqlServer, new DataConnectionScopeOptions { ConfigureCommand = _ => throw failure });

		Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => scope.CreateCommand()));
		Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => Repository(scope).ExecuteAsync(DataCommand.Text("UPDATE Notes SET Text = 'a'"))));

		Assert.Equal(2, connection.CreatedCommands.Count);
		Assert.All(connection.CreatedCommands, c => Assert.True(c.IsDisposed));
	}

	[Fact]
	public void ThrowingHook_OnTheSavepointCommand_LeavesTheSavepointWaiting()
	{
		var failure = new InvalidOperationException("hook");
		int calls = 0;
		var connection = new FakeRepoConnection();
		using var scope = new DataConnectionScope(connection, SqlDialect.PostgreSql, new DataConnectionScopeOptions { ConfigureCommand = command =>
		{
			if (calls++ == 0)
			{
				throw failure;
			}

			Record(command);
		} });
		using IDataTransaction transaction = scope.BeginTransaction();
		IDataTransaction savepoint = scope.BeginSavepoint("sp");

		Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => scope.CreateCommand()));
		Assert.True(Assert.Single(connection.CreatedCommands).IsDisposed);

		using DbCommand command = scope.CreateCommand();
		savepoint.Commit();

		Assert.Equal(2, _configured.Count);
		Assert.Equal("SAVEPOINT sp; ", _configured[0].Command.CommandText);
		Assert.Same(command, _configured[1].Command);
	}

	[Fact]
	public void ScopeFactory_PassesItsHookToTheScopes()
	{
		var factory = new DataConnectionScopeFactory(new SingleConnectionFactory(), options: new DataConnectionScopeOptions { ConfigureCommand = Record });

		using IDataConnectionScope scope = factory.CreateScope();
		using DbCommand command = scope.CreateCommand();

		Assert.Same(command, Assert.Single(_configured).Command);
	}

	private sealed class SingleConnectionFactory : IDataConnectionFactory
	{
		public string ProviderInvariantName => DbProviders.MsSqlServer.InvariantName;
		public string ConnectionString => string.Empty;
		public SqlDialect Dialect => SqlDialect.SqlServer;

		public DbConnection CreateConnection() => new FakeRepoConnection();

		public DbConnection CreateOpenConnection()
		{
			DbConnection connection = CreateConnection();
			connection.Open();
			return connection;
		}

		public Task<DbConnection> CreateOpenConnectionAsync(CancellationToken cancellationToken = default) =>
			Task.FromResult(CreateOpenConnection());
	}
}
