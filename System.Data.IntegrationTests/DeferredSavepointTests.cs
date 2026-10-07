using System.ComponentModel.DataAnnotations.Schema;

using Npgsql;

using System.Data.IntegrationTests.Support;

namespace System.Data.IntegrationTests;

/// <summary>On PostgreSQL a savepoint and its release travel with the next command instead of a round trip each.</summary>
public sealed class DeferredSavepointTests(PostgreSqlFixture db) : IClassFixture<PostgreSqlFixture>
{
	[Fact]
	public async Task Savepoint_TravelsWithTheNextCommand_ItsReleaseWithTheOneAfter()
	{
		await using NpgsqlSession session = await NpgsqlSession.StartAsync(db);

		await using (IDataTransaction transaction = await session.Scope.BeginTransactionAsync())
		{
			await session.Marks.InsertAsync(new Mark { Id = 1, Name = "a" });
			session.Log.Clear();
			await using (IDataTransaction savepoint = await session.Scope.BeginSavepointAsync())
			{
				await session.Marks.InsertAsync(new Mark { Id = 2, Name = "b" });
				await savepoint.CommitAsync();
			}

			await session.Marks.InsertAsync(new Mark { Id = 3, Name = "c" });
			await transaction.CommitAsync();
		}

		// The two inserts and the commit: no round trip of its own for the savepoint or its release.
		Assert.Equal(3, session.Log.RoundTrips);
		Assert.Equal(3, await session.CountAsync());
	}

	[Fact]
	public async Task Savepoint_RolledBackAfterACommand_UndoesIt()
	{
		await using NpgsqlSession session = await NpgsqlSession.StartAsync(db);

		await using (IDataTransaction transaction = await session.Scope.BeginTransactionAsync())
		{
			await session.Marks.InsertAsync(new Mark { Id = 1, Name = "a" });
			await using (IDataTransaction savepoint = await session.Scope.BeginSavepointAsync())
			{
				await session.Marks.InsertAsync(new Mark { Id = 2, Name = "b" });
				await savepoint.RollbackAsync();
			}

			await transaction.CommitAsync();
		}

		Assert.Equal(1, await session.CountAsync());
	}

	[Fact]
	public async Task Savepoint_RolledBackBeforeAnyCommand_SendsNothing()
	{
		await using NpgsqlSession session = await NpgsqlSession.StartAsync(db);

		await using (IDataTransaction transaction = await session.Scope.BeginTransactionAsync())
		{
			await session.Marks.InsertAsync(new Mark { Id = 1, Name = "a" });
			session.Log.Clear();
			await using (IDataTransaction savepoint = await session.Scope.BeginSavepointAsync())
			{
				await savepoint.RollbackAsync();
			}

			await session.Marks.InsertAsync(new Mark { Id = 2, Name = "b" });
			await transaction.CommitAsync();
		}

		Assert.Equal(2, session.Log.RoundTrips);
		Assert.Equal(2, await session.CountAsync());
	}

	[Fact]
	public async Task Savepoint_ConflictingInsert_RollsBackToIt_AndTheTransactionCommits()
	{
		await using NpgsqlSession session = await NpgsqlSession.StartAsync(db);

		await using (IDataTransaction transaction = await session.Scope.BeginTransactionAsync())
		{
			await session.Marks.InsertAsync(new Mark { Id = 1, Name = "a" });
			await using (IDataTransaction savepoint = await session.Scope.BeginSavepointAsync())
			{
				await Assert.ThrowsAsync<PostgresException>(() => session.Marks.InsertAsync(new Mark { Id = 1, Name = "again" }));
				await savepoint.RollbackAsync();
			}

			await session.Marks.InsertAsync(new Mark { Id = 2, Name = "b" });
			await transaction.CommitAsync();
		}

		Assert.Equal(2, await session.CountAsync());
	}

	[Fact]
	public async Task Savepoint_NestedReleasedThenOuterRolledBack_UndoesBoth()
	{
		await using NpgsqlSession session = await NpgsqlSession.StartAsync(db);

		await using (IDataTransaction transaction = await session.Scope.BeginTransactionAsync())
		{
			await using (IDataTransaction outer = await session.Scope.BeginSavepointAsync())
			{
				await session.Marks.InsertAsync(new Mark { Id = 1, Name = "a" });
				await using (IDataTransaction inner = await session.Scope.BeginSavepointAsync())
				{
					await session.Marks.InsertAsync(new Mark { Id = 2, Name = "b" });
					await inner.CommitAsync();
				}

				await outer.RollbackAsync();
			}

			await session.Marks.InsertAsync(new Mark { Id = 3, Name = "c" });
			await transaction.CommitAsync();
		}

		Assert.Equal(1, await session.CountAsync());
	}

	[Fact]
	public async Task Savepoint_ACommandTheCallerCreates_IsInsideIt()
	{
		await using NpgsqlSession session = await NpgsqlSession.StartAsync(db);

		await using (IDataTransaction transaction = await session.Scope.BeginTransactionAsync())
		{
			await using (IDataTransaction savepoint = await session.Scope.BeginSavepointAsync())
			{
				await using (Common.DbCommand command = session.Scope.CreateCommand())
				{
					command.CommandText = "INSERT INTO \"Marks\" VALUES (1, 'a')";
					_ = await command.ExecuteNonQueryAsync();
				}

				await savepoint.RollbackAsync();
			}

			await transaction.CommitAsync();
		}

		Assert.Equal(0, await session.CountAsync());
	}
}

[Table("Marks")]
[DataRecord]
public sealed class Mark
{
	public int Id { get; set; }

	public string Name { get; set; } = "";
}
