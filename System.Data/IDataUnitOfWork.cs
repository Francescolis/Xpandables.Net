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
using System.Diagnostics.CodeAnalysis;

namespace System.Data;

/// <summary>
/// Defines a unit of work pattern for ADO.NET operations, providing transaction management
/// and repository access within a single database connection scope.
/// </summary>
/// <remarks>
/// <para>
/// Unlike EF Core's unit of work which tracks changes and commits them on SaveChanges,
/// ADO.NET operations execute immediately. This unit of work provides:
/// <list type="bullet">
/// <item>Shared database connection across repositories</item>
/// <item>Explicit transaction management with commit/rollback</item>
/// <item>Repository factory for creating typed repositories</item>
/// </list>
/// </para>
/// <para>
/// For transactional operations, use <see cref="BeginTransactionAsync"/> to start a transaction,
/// perform operations through repositories, then commit or rollback.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// await using var unitOfWork = await unitOfWorkFactory.CreateAsync(cancellationToken);
/// await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken: cancellationToken);
/// 
/// var orderRepo = unitOfWork.GetRepository&lt;Order&gt;();
/// var itemRepo = unitOfWork.GetRepository&lt;OrderItem&gt;();
/// 
/// await orderRepo.InsertAsync(order, cancellationToken);
/// await itemRepo.InsertAsync(items, cancellationToken);
/// 
/// await transaction.CommitAsync(cancellationToken);
/// </code>
/// </example>
public interface IDataUnitOfWork : IDisposable, IAsyncDisposable
{
	/// <summary>
	/// Gets the connection scope managed by this unit of work.
	/// </summary>
	IDataConnectionScope ConnectionScope { get; }

	/// <summary>
	/// Gets the current active transaction, if any.
	/// </summary>
	IDataTransaction? CurrentTransaction { get; }

	/// <summary>
	/// Gets a value indicating whether a transaction is currently active.
	/// </summary>
	bool HasActiveTransaction { get; }

	/// <summary>
	/// Gets a repository for the specified entity type.
	/// </summary>
	/// <typeparam name="TEntity">The entity type.</typeparam>
	/// <returns>A repository instance for the entity type.</returns>
	IDataRepository<TEntity> GetRepository<TEntity>()
		where TEntity : class;

	/// <summary>
	/// Begins a new database transaction asynchronously, or joins the active one
	/// (see <see cref="IDataConnectionScope.BeginTransactionAsync"/>).
	/// </summary>
	/// <param name="isolationLevel">The isolation level for the transaction; <see cref="IsolationLevel.Unspecified"/>
	/// leaves it to the provider.</param>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>The transaction instance.</returns>
	/// <exception cref="InvalidOperationException">Thrown when a transaction is already active at another isolation level
	/// than the one asked for.</exception>
	Task<IDataTransaction> BeginTransactionAsync(
		IsolationLevel isolationLevel = IsolationLevel.Unspecified,
		CancellationToken cancellationToken = default);

	/// <summary>
	/// Begins a new database transaction synchronously, or joins the active one
	/// (see <see cref="IDataConnectionScope.BeginTransactionAsync"/>).
	/// </summary>
	/// <param name="isolationLevel">The isolation level for the transaction; <see cref="IsolationLevel.Unspecified"/>
	/// leaves it to the provider.</param>
	/// <returns>The transaction instance.</returns>
	/// <exception cref="InvalidOperationException">Thrown when a transaction is already active at another isolation level
	/// than the one asked for.</exception>
	IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.Unspecified);

	/// <summary>
	/// Runs <paramref name="operation"/> in a transaction and commits it. On a transient failure
	/// (<see cref="SqlDialectDefinition.IsTransient"/>: a deadlock, a serialization failure, a lost connection) the
	/// transaction is rolled back and the whole operation runs again in a new one, as <see cref="DataRetryOptions"/> allows.
	/// Inside a transaction already active — local or an ambient <see cref="Transactions.TransactionScope"/> — the operation
	/// runs once in it and nothing is retried. A transient failure while beginning a transaction is retried too.
	/// </summary>
	/// <typeparam name="TState">The state passed to the operation, so that it needs no closure.</typeparam>
	/// <typeparam name="TResult">The operation's result.</typeparam>
	/// <param name="state">The state passed to the operation.</param>
	/// <param name="operation">The work; it may run more than once, so it must not have effects outside the database.</param>
	/// <param name="isolationLevel">The isolation level of each transaction.</param>
	/// <param name="cancellationToken">A token to cancel the operation and the delays between attempts.</param>
	/// <returns>The operation's result, once committed.</returns>
	/// <exception cref="DataCommitOutcomeUnknownException">The database did not confirm the commit: the work is not run again.</exception>
	Task<TResult> ExecuteInTransactionAsync<TState, TResult>(
		TState state,
		Func<TState, CancellationToken, ValueTask<TResult>> operation,
		IsolationLevel isolationLevel = IsolationLevel.Unspecified,
		CancellationToken cancellationToken = default) =>
		DataTransactionRunner.RunAsync(this, state, operation, isolationLevel, cancellationToken);
}
