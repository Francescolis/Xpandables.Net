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
using System.Diagnostics.CodeAnalysis;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Microsoft.EntityFramework;

/// <summary>
/// Represents a unit of work over one context: its repositories share that context, and its saves write their changes
/// together. It opens no transaction of its own: a save runs in EF Core's transaction, or in the one begun or used
/// through this unit of work.
/// <para> For best practices, consider using directly the target data access technology (e.g., Entity Framework Core,
/// Hibernate, Dapper) to leverage its full capabilities and optimizations).</para>
/// </summary>
/// <remarks>Disposing <see cref="EntityUnitOfWork{TContext}"/> does not dispose the context, which belongs to the
/// container that created it; once disposed, its members throw <see cref="ObjectDisposedException"/>.</remarks>
public interface IEntityUnitOfWork : IDisposable, IAsyncDisposable
{
	/// <summary>
	/// Returns the repository of the specified type.
	/// </summary>
	/// <typeparam name="TRepository">The type of the repository.</typeparam>
	/// <returns>The repository instance.</returns>
	/// <remarks>A registered repository (class or interface) is resolved from the container; an unregistered class is
	/// built with its dependencies from the container, given the unit of work's context when a constructor takes it.
	/// Either way, a repository that implements <see cref="IDataContextReceiver{TDataContext}"/> receives the unit of
	/// work's context.</remarks>
	/// <exception cref="InvalidOperationException">An interface or abstract repository type is not registered, or an
	/// unregistered class has no constructor the unit of work can call.</exception>
	TRepository GetRepository<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TRepository>()
	   where TRepository : class, IEntityRepository;

	/// <summary>
	/// Begins a new transaction asynchronously.
	/// </summary>
	/// <param name="cancellationToken"> A token to cancel the operation.</param>
	/// <remarks>The transaction is begun on the context's connection (<c>Database.BeginTransactionAsync</c>); the saves
	/// of this unit of work join it until it ends. This method is typically used to group a series of operations
	/// that should be executed as a single unit of work.</remarks>
	/// <returns>An <see cref="IDbContextTransaction"/> that represents the transaction. Commit it to keep the changes;
	/// disposing it never commits: it rolls back a transaction that was not committed.</returns>
	Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// Begins a new transaction within the current unit of work.
	/// </summary>
	/// <remarks>The transaction is begun on the context's connection (<c>Database.BeginTransaction</c>); the saves of
	/// this unit of work join it until it ends. Ensure that only one transaction is active at a time within the same
	/// unit of work.</remarks>
	/// <returns>An <see cref="IDbContextTransaction"/> instance representing the transaction.
	/// Use this object to manage the transaction's lifecycle: commit it to keep the changes; disposing it never
	/// commits: it rolls back a transaction that was not committed.</returns>
	IDbContextTransaction BeginTransaction();

	/// <summary>
	/// Associates the specified transaction with the current database context for asynchronous operations.
	/// </summary>
	/// <remarks>This method allows you to execute database operations within the context of the provided
	/// transaction. The transaction stays under the control of its owner, who commits, rolls back and disposes
	/// it.</remarks>
	/// <param name="transaction">The <see cref="DbTransaction"/> to be used for database operations. Cannot be <see langword="null"/>.</param>
	/// <param name="cancellationToken">A token to monitor for cancellation requests. 
	/// The default value is <see cref="CancellationToken.None"/>.</param>
	/// <returns>An <see cref="IDbContextTransaction"/> that represents the transaction. Disposing it never commits;
	/// it releases the context from the transaction without disposing <paramref name="transaction"/>.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="transaction"/> is <see langword="null"/>.</exception>
	/// <exception cref="InvalidOperationException">EF Core returned no transaction.</exception>
	Task<IDbContextTransaction> UseTransactionAsync(
		DbTransaction transaction,
		CancellationToken cancellationToken = default);

	/// <summary>
	/// Associates an existing <see cref="DbTransaction"/> with the current unit of work.
	/// </summary>
	/// <remarks>This method allows the unit of work to operate within the context of a pre-existing database
	/// transaction. The caller is responsible for managing the lifecycle of the provided transaction, including
	/// committing or rolling it back.</remarks>
	/// <param name="transaction">The <see cref="DbTransaction"/> to be used by the unit of work. Cannot be <see langword="null"/>.</param>
	/// <returns>An <see cref="IDbContextTransaction"/> instance that represents the scope of the transaction. Disposing
	/// it never commits; it releases the context from the transaction without disposing
	/// <paramref name="transaction"/>.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="transaction"/> is <see langword="null"/>.</exception>
	/// <exception cref="InvalidOperationException">EF Core returned no transaction.</exception>
	IDbContextTransaction UseTransaction(DbTransaction transaction);

	/// <summary>
	/// Saves all changes made in this unit of work.
	/// </summary>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The number of state entries written to the database.</returns>
	/// <remarks>The context saves through its execution strategy, in its own transaction or in the one begun or used
	/// through this unit of work. With a retrying strategy, EF Core requires such a transaction to run inside
	/// <c>Database.CreateExecutionStrategy()</c> as a whole. EF Core's exceptions are not wrapped.</remarks>
	/// <exception cref="DbUpdateConcurrencyException">A concurrency token did not match.</exception>
	/// <exception cref="DbUpdateException">The database rejected the changes.</exception>
	Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// Saves all changes made in the current context to the underlying data store.
	/// </summary>
	/// <returns>The number of state entries written to the data store. Returns 0 if no changes were made.</returns>
	/// <remarks>The context saves through its execution strategy, in its own transaction or in the one begun or used
	/// through this unit of work. With a retrying strategy, EF Core requires such a transaction to run inside
	/// <c>Database.CreateExecutionStrategy()</c> as a whole. EF Core's exceptions are not wrapped.</remarks>
	/// <exception cref="DbUpdateConcurrencyException">A concurrency token did not match.</exception>
	/// <exception cref="DbUpdateException">The database rejected the changes.</exception>
	int SaveChanges();
}

/// <summary>
/// Represents a unit of work over a context of type <typeparamref name="TContext"/>.
/// </summary>
/// <typeparam name="TContext">The type of the context.</typeparam>
public interface IEntityUnitOfWork<TContext> : IEntityUnitOfWork
	where TContext : DataContext;
