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

namespace System.Data;

/// <summary>
/// Represents a database transaction with explicit commit and rollback operations.
/// </summary>
/// <remarks>
/// <para>
/// This interface wraps a <see cref="DbTransaction"/> and provides a consistent API for 
/// transaction management in ADO.NET operations.
/// </para>
/// <para>
/// Transactions should be committed explicitly using <see cref="CommitAsync"/> or <see cref="Commit"/>.
/// If the transaction is disposed without being committed, it will be rolled back automatically.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// await using var transaction = await scope.BeginTransactionAsync(cancellationToken: cancellationToken);
/// try
/// {
///     // Perform database operations...
///     await transaction.CommitAsync(cancellationToken);
/// }
/// catch
/// {
///     await transaction.RollbackAsync(cancellationToken);
///     throw;
/// }
/// </code>
/// </example>
public interface IDataTransaction : IDisposable, IAsyncDisposable
{
    /// <summary>
    /// Gets the underlying <see cref="DbTransaction"/>.
    /// </summary>
    /// <remarks>
    /// Use this property when you need to pass the transaction to methods that 
    /// require a <see cref="DbTransaction"/> directly.
    /// </remarks>
    DbTransaction DbTransaction { get; }

    /// <summary>
    /// Gets the isolation level of the transaction.
    /// </summary>
    IsolationLevel IsolationLevel { get; }

    /// <summary>
    /// Gets a value indicating whether the transaction has been completed 
    /// (either committed or rolled back).
    /// </summary>
    bool IsCompleted { get; }

    /// <summary>
    /// Gets a value indicating whether the transaction was committed successfully.
    /// </summary>
    bool IsCommitted { get; }

    /// <summary>
    /// Gets a value indicating whether the transaction was rolled back.
    /// </summary>
    bool IsRolledBack { get; }

    /// <summary>
    /// Commits the transaction asynchronously.
    /// </summary>
    /// <param name="cancellationToken">A token passed to the asynchronous callbacks run after the commit; the commit itself
    /// is never cancelled, since a commit cancelled once sent would have an unknown outcome.</param>
    /// <returns>A task representing the asynchronous commit operation.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the transaction has already been completed.
    /// </exception>
    /// <exception cref="DataCommitOutcomeUnknownException">The provider's commit failed: the outcome is unknown. The library does not roll it back; the provider transaction is disposed, which on some providers aborts what the server still holds open.</exception>
    Task CommitAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Commits the transaction synchronously.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the transaction has already been completed.
    /// </exception>
    /// <exception cref="DataCommitOutcomeUnknownException">The provider's commit failed: the outcome is unknown. The library does not roll it back; the provider transaction is disposed, which on some providers aborts what the server still holds open.</exception>
    void Commit();

    /// <summary>
    /// Rolls back the transaction asynchronously.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous rollback operation.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the transaction has already been completed.
    /// </exception>
    Task RollbackAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Rolls back the transaction synchronously.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the transaction has already been completed.
    /// </exception>
    void Rollback();

    /// <summary>
    /// Registers a callback that runs once the work of this transaction is committed: after this transaction's commit
    /// or, for a transaction joined to another, a savepoint or an ambient <see cref="Transactions.Transaction"/>, after
    /// the outermost commit. It never runs when that work is rolled back.
    /// </summary>
    /// <remarks>Registered once the outermost transaction has committed, the callback runs at once; a joined or ambient
    /// handle that reports <see cref="IsCommitted"/> still waits for the outermost commit. Callbacks run after the commit,
    /// one after the other in registration order (an ambient transaction may report its outcome on another thread); one
    /// that throws neither fails the commit nor stops the others (its failure is logged). A rollback to a savepoint drops
    /// the callbacks registered after that savepoint was set. A commit whose outcome is unknown
    /// (<see cref="DataCommitOutcomeUnknownException"/>) runs none.</remarks>
    /// <param name="callback">The action to run after the commit.</param>
    /// <exception cref="ArgumentNullException"><paramref name="callback"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The transaction has been rolled back, or disposed without a commit.</exception>
    void OnCommitted(Action callback);

    /// <summary>
    /// Registers an asynchronous callback that runs once the work of this transaction is committed, as
    /// <see cref="OnCommitted(Action)"/> does: <see cref="CommitAsync"/> awaits it with its own token, after the callbacks
    /// registered before it; <see cref="Commit"/> and an ambient transaction's completion wait for it on the committing
    /// thread. A callback that fails is logged and neither fails the commit nor stops the others.
    /// </summary>
    /// <remarks>A callback run by <see cref="Commit"/>, by an ambient transaction's completion, or registered after the
    /// outermost commit is waited on synchronously: one that resumes on a single-threaded
    /// <see cref="SynchronizationContext"/> (a UI thread, for instance) deadlocks there. Write its awaits with
    /// <c>ConfigureAwait(false)</c>.</remarks>
    /// <param name="callback">The callback to run after the commit.</param>
    /// <exception cref="ArgumentNullException"><paramref name="callback"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The transaction has been rolled back, or its commit has an unknown outcome.</exception>
    void OnCommitted(Func<CancellationToken, ValueTask> callback);
}
