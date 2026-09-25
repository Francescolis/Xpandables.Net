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
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;

namespace System.Data;

/// <summary>
/// Provides an ADO.NET implementation of <see cref="IDataUnitOfWork"/>.
/// </summary>
/// <remarks>
/// <para>
/// This unit of work manages a single database connection scope and provides
/// repository access and transaction management for ADO.NET operations.
/// </para>
/// <para>
/// Repositories created through this unit of work share the same connection
/// and transaction context, ensuring consistency across operations.
/// </para>
/// <para>
/// Registered in a container, the unit of work runs on the container's <see cref="IDataConnectionScope"/> of the
/// request — the one injected repositories use — so a transaction begun here covers them too, and the container
/// disposes that scope. Created from an <see cref="IDataConnectionScopeFactory"/> (as
/// <see cref="DataUnitOfWorkFactory"/> does), it owns the scope it creates and disposes it with itself.
/// </para>
/// </remarks>
#pragma warning disable CA1063 // Implement IDisposable correctly - simplified for sealed-like behavior
[RequiresUnreferencedCode("Mapping rows to entities reads the entity type's constructors and properties reflectively.")]
public class DataUnitOfWork : IDataUnitOfWork
{
	private readonly IDataConnectionScope _connectionScope;
	private readonly bool _ownsConnectionScope;
	private readonly IDataSqlServiceAccessor _sqlServiceAccessor;
	private readonly IDataCommandInterceptor _interceptor;
	private readonly ConcurrentDictionary<Type, object> _repositories = new();
	private readonly Lock _repositoryLock = new();
	private int _disposed;

	/// <summary>
	/// Initializes a new instance of the <see cref="DataUnitOfWork"/> class.
	/// The connection scope is created internally from the supplied factory,
	/// making this unit of work the sole owner of the connection lifecycle.
	/// </summary>
	/// <param name="connectionScopeFactory">The factory used to create the connection scope. Must not be null.</param>
	/// <param name="sqlServiceAccessor">The accessor providing SQL builder and mapper services. Must not be null.</param>
	/// <param name="interceptor">The optional command interceptor for logging and telemetry.
	/// When <see langword="null"/>, <see cref="DataCommandInterceptor.Default"/> is used.</param>
	public DataUnitOfWork(
		IDataConnectionScopeFactory connectionScopeFactory,
		IDataSqlServiceAccessor sqlServiceAccessor,
		IDataCommandInterceptor? interceptor = null)
	{
		ArgumentNullException.ThrowIfNull(connectionScopeFactory);
		ArgumentNullException.ThrowIfNull(sqlServiceAccessor);
		_connectionScope = connectionScopeFactory.CreateScope();
		_ownsConnectionScope = true;
		_sqlServiceAccessor = sqlServiceAccessor;
		_interceptor = interceptor ?? DataCommandInterceptor.Default;
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="DataUnitOfWork"/> class on a connection scope it does not own:
	/// typically the container's scope of the request, shared with the repositories injected in it.
	/// </summary>
	/// <remarks>Disposing the unit of work leaves <paramref name="connectionScope"/> to its owner.</remarks>
	/// <param name="connectionScope">The connection scope to run on. Must not be null.</param>
	/// <param name="sqlServiceAccessor">The accessor providing SQL builder and mapper services. Must not be null.</param>
	/// <param name="interceptor">The optional command interceptor for logging and telemetry.
	/// When <see langword="null"/>, <see cref="DataCommandInterceptor.Default"/> is used.</param>
	public DataUnitOfWork(
		IDataConnectionScope connectionScope,
		IDataSqlServiceAccessor sqlServiceAccessor,
		IDataCommandInterceptor? interceptor = null)
	{
		_connectionScope = connectionScope ?? throw new ArgumentNullException(nameof(connectionScope));
		_sqlServiceAccessor = sqlServiceAccessor ?? throw new ArgumentNullException(nameof(sqlServiceAccessor));
		_interceptor = interceptor ?? DataCommandInterceptor.Default;
	}

	/// <inheritdoc />
	public IDataConnectionScope ConnectionScope
	{
		get
		{
			ThrowIfDisposed();
			return _connectionScope;
		}
	}

	/// <inheritdoc />
	public IDataTransaction? CurrentTransaction
	{
		get
		{
			ThrowIfDisposed();
			return _connectionScope.CurrentTransaction;
		}
	}

	/// <inheritdoc />
	public bool HasActiveTransaction
	{
		get
		{
			ThrowIfDisposed();
			return _connectionScope.HasActiveTransaction;
		}
	}

	/// <inheritdoc />
	public virtual IDataRepository<TEntity> GetRepository<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity>()
		where TEntity : class
	{
		ThrowIfDisposed();

		Type key = typeof(TEntity);

		// Fast path: cached instance is still alive
		if (_repositories.TryGetValue(key, out object? cached) && cached is IDataRepository<TEntity> repo && !IsDisposed(repo))
		{
			return repo;
		}

		// Slow path: replace the stale entry and dispose whatever it displaced.
		//
		// The previous check-then-assign let two callers each construct a repository; one was handed
		// back untracked and never disposed, and the entry it overwrote was dropped just as silently.
		// A repository owns no connection of its own — the scope does — but it is still IDisposable,
		// and leaking one per race is the kind of thing that only shows up under load.
		IDataRepository<TEntity> fresh = CreateRepository<TEntity>();

		lock (_repositoryLock)
		{
			if (_repositories.TryGetValue(key, out object? current)
				&& current is IDataRepository<TEntity> live
				&& !IsDisposed(live))
			{
				// Another caller won; discard ours rather than orphan theirs.
				(fresh as IDisposable)?.Dispose();
				return live;
			}

			_repositories[key] = fresh;

			if (current is IDisposable staleDisposable)
			{
				staleDisposable.Dispose();
			}
		}

		return fresh;
	}

	/// <summary>
	/// Creates a new repository instance for the specified entity type.
	/// </summary>
	/// <typeparam name="TEntity">The entity type.</typeparam>
	/// <returns>A new repository instance.</returns>
	protected virtual IDataRepository<TEntity> CreateRepository<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TEntity>()
		where TEntity : class
	{
		return new DataRepository<TEntity>(_connectionScope, _sqlServiceAccessor, _interceptor);
	}

	/// <inheritdoc />
	public virtual async Task<IDataTransaction> BeginTransactionAsync(
		IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
		CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();
		return await _connectionScope.BeginTransactionAsync(isolationLevel, cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public virtual IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted)
	{
		ThrowIfDisposed();
		return _connectionScope.BeginTransaction(isolationLevel);
	}

	/// <summary>
	/// Throws if the unit of work has been disposed.
	/// </summary>
	protected void ThrowIfDisposed()
	{
		ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
	}

	/// <summary>
	/// Determines whether the specified repository instance has been disposed.
	/// </summary>
	/// <param name="repository">The repository to check.</param>
	/// <returns><see langword="true"/> if the repository is disposed; otherwise, <see langword="false"/>.</returns>
	private static bool IsDisposed(object repository)
	{
		try
		{
			// Attempt a lightweight operation that throws ObjectDisposedException if disposed.
			// CountAsync/QueryAsync all call ThrowIfDisposed() internally, but we use
			// a direct property access on the connection scope via the repository's interface
			// to avoid side effects.
			if (repository is IDisposableCheck check)
			{
				return check.IsDisposed;
			}

			return false;
		}
		catch (ObjectDisposedException)
		{
			return true;
		}
	}

	/// <inheritdoc />
	/// <remarks>
	/// Every repository is disposed even if one of them throws, and the connection scope — the thing
	/// that actually holds the database connection — is released in a <see langword="finally"/>. The
	/// previous straight-line loop abandoned disposal at the first failure, leaking the connection.
	/// Failures are aggregated so none is silently swallowed.
	/// </remarks>
	public void Dispose()
	{
		// Atomic: a Dispose racing a DisposeAsync ran the repositories' and the scope's disposal twice.
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}

		List<Exception>? failures = null;

		try
		{
			foreach (object repo in _repositories.Values)
			{
				try
				{
					(repo as IDisposable)?.Dispose();
				}
#pragma warning disable CA1031 // Disposal must continue past a failing repository.
				catch (Exception exception)
#pragma warning restore CA1031
				{
					(failures ??= []).Add(exception);
				}
			}

			_repositories.Clear();
		}
		finally
		{
			if (_ownsConnectionScope)
			{
				_connectionScope.Dispose();
			}
		}

		GC.SuppressFinalize(this);

		ThrowIfAny(failures);
	}

	/// <inheritdoc />
	/// <remarks>See <see cref="Dispose"/>: disposal is fail-safe and the connection scope is always released.</remarks>
	public async ValueTask DisposeAsync()
	{
		// Atomic: a Dispose racing a DisposeAsync ran the repositories' and the scope's disposal twice.
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}

		List<Exception>? failures = null;

		try
		{
			foreach (object repo in _repositories.Values)
			{
				try
				{
					switch (repo)
					{
						case IAsyncDisposable asyncDisposable:
							await asyncDisposable.DisposeAsync().ConfigureAwait(false);
							break;
						case IDisposable disposable:
							disposable.Dispose();
							break;
						default:
							break;
					}
				}
#pragma warning disable CA1031 // Disposal must continue past a failing repository.
				catch (Exception exception)
#pragma warning restore CA1031
				{
					(failures ??= []).Add(exception);
				}
			}

			_repositories.Clear();
		}
		finally
		{
			if (_ownsConnectionScope)
			{
				await _connectionScope.DisposeAsync().ConfigureAwait(false);
			}
		}

		GC.SuppressFinalize(this);

		ThrowIfAny(failures);
	}

	private static void ThrowIfAny(List<Exception>? failures)
	{
		if (failures is null)
		{
			return;
		}

		if (failures.Count == 1)
		{
			ExceptionDispatchInfo.Capture(failures[0]).Throw();
		}

		throw new AggregateException("One or more repositories failed to dispose.", failures);
	}
}
