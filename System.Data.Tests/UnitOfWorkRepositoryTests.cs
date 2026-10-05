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
using System.Data.Tests.Support;

namespace System.Data.Tests;

/// <summary>
/// A unit of work keeps one repository per entity type, whoever asks first, and disposes every one it made.
/// </summary>
public sealed class UnitOfWorkRepositoryTests
{
	[Fact]
	public async Task Racing_first_requests_share_one_repository()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE RowWidgets (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)");
		await using var unitOfWork = new DataUnitOfWork(db.Scope, db.Accessor);

		IDataRepository<RowWidget>[] repositories = await Task.WhenAll(Enumerable.Range(0, 32)
			.Select(_ => Task.Run(unitOfWork.GetRepository<RowWidget>)));

		Assert.Single(repositories.Distinct());
	}

	[Fact]
	public async Task A_repository_made_while_the_unit_of_work_disposes_is_disposed_and_refused()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE RowWidgets (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)");
		var unitOfWork = new GatedUnitOfWork(db);
		Task<IDataRepository<RowWidget>> asking = Task.Run(unitOfWork.GetRepository<RowWidget>);
		await unitOfWork.Creating.Task;

		await unitOfWork.DisposeAsync();
		unitOfWork.Release.SetResult();

		_ = await Assert.ThrowsAsync<ObjectDisposedException>(() => asking);
		_ = Assert.Throws<ObjectDisposedException>(() => unitOfWork.Made!.QueryAsync(DataQuery.For<RowWidget>().Build()));
	}

	/// <summary>A unit of work whose repository creation waits until it is released.</summary>
	private sealed class GatedUnitOfWork(SqliteDb db) : DataUnitOfWork(db.Scope, db.Accessor)
	{
		public TaskCompletionSource Creating { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public IDataRepository<RowWidget>? Made { get; private set; }

		protected override IDataRepository<TEntity> CreateRepository<TEntity>()
		{
			IDataRepository<TEntity> made = base.CreateRepository<TEntity>();
			Made = (IDataRepository<RowWidget>)made;
			Creating.SetResult();
			Release.Task.Wait();
			return made;
		}
	}

	[Fact]
	public async Task Disposal_disposes_every_repository_made()
	{
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE RowWidgets (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)");
		var unitOfWork = new DataUnitOfWork(db.Scope, db.Accessor);
		IDataRepository<RowWidget> widgets = unitOfWork.GetRepository<RowWidget>();
		IDataRepository<RowItem> items = unitOfWork.GetRepository<RowItem>();

		await unitOfWork.DisposeAsync();

		_ = Assert.Throws<ObjectDisposedException>(() => widgets.QueryAsync(DataQuery.For<RowWidget>().Build()));
		_ = Assert.Throws<ObjectDisposedException>(() => items.QueryAsync(DataQuery.For<RowItem>().Build()));
	}
}
