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
/// Built from an <see cref="IDataConnectionScopeFactory"/>, the unit of work creates and owns its
/// <see cref="IDataConnectionScope"/> and disposes it with itself. Built over an <see cref="IDataConnectionScope"/>
/// (the DI registrations), it borrows the scope and leaves its disposal to the owner.
/// </para>
/// </remarks>
public class DataUnitOfWork : IDataUnitOfWork
{
	private readonly IDataConnectionScope _connectionScope;
	private readonly IDataSqlServiceAccessor _sqlServiceAccessor;
	private readonly IDataCommandInterceptor _interceptor;
	private readonly bool _ownsConnectionScope;
	// One repository per entity type, read and written under the lock; created when the first repository is asked for.
	private Dictionary<Type, object>? _repositories;
	private readonly Lock _repositoryLock = new();
	private volatile bool _isDisposed;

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
		_sqlServiceAccessor = sqlServiceAccessor ?? throw new ArgumentNullException(nameof(sqlServiceAccessor));
		_connectionScope = connectionScopeFactory.CreateScope();
		_interceptor = interceptor ?? DataCommandInterceptor.Default;
		_ownsConnectionScope = true;
	}

	/// <summary>
	/// Initializes a unit of work over a connection scope it borrows — the scope of the current DI scope, shared with
	/// every repository resolved there. The unit of work never disposes a borrowed scope.
	/// </summary>
	/// <param name="connectionScope">The connection scope, owned by the caller (usually the DI container).</param>
	/// <param name="sqlServiceAccessor">The SQL builder and mapper.</param>
	/// <param name="interceptor">The command interceptor, or <see langword="null"/> for
	/// <see cref="DataCommandInterceptor.Default"/>, which does nothing.</param>
	/// <exception cref="ArgumentNullException"><paramref name="connectionScope"/> or
	/// <paramref name="sqlServiceAccessor"/> is null.</exception>
	public DataUnitOfWork(
		IDataConnectionScope connectionScope,
		IDataSqlServiceAccessor sqlServiceAccessor,
		IDataCommandInterceptor? interceptor = null)
		: this(connectionScope, sqlServiceAccessor, interceptor, ownsConnectionScope: false)
	{
	}

	internal DataUnitOfWork(
		IDataConnectionScope connectionScope,
		IDataSqlServiceAccessor sqlServiceAccessor,
		IDataCommandInterceptor? interceptor,
		bool ownsConnectionScope)
	{
		_connectionScope = connectionScope ?? throw new ArgumentNullException(nameof(connectionScope));
		_sqlServiceAccessor = sqlServiceAccessor ?? throw new ArgumentNullException(nameof(sqlServiceAccessor));
		_interceptor = interceptor ?? DataCommandInterceptor.Default;
		_ownsConnectionScope = ownsConnectionScope;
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
	public virtual IDataRepository<TEntity> GetRepository<TEntity>()
		where TEntity : class
	{
		ThrowIfDisposed();

		Type key = typeof(TEntity);

		// Fast path: cached instance is still alive
		lock (_repositoryLock)
		{
			if (_repositories is not null
				&& _repositories.TryGetValue(key, out object? cached)
				&& cached is IDataRepository<TEntity> repo
				&& !IsDisposed(repo))
			{
				return repo;
			}
		}

		// Slow path: replace the stale entry and dispose whatever it displaced.
		//
		// The check and the assignment happen under the lock, so two racing callers end up with the same
		// repository: the loser disposes the one it built, and a displaced stale entry is disposed too.
		// A repository owns no connection of its own — the scope does — but it is still IDisposable.
		IDataRepository<TEntity> fresh = CreateRepository<TEntity>();

		lock (_repositoryLock)
		{
			// Disposal empties the table under this lock after marking the unit of work disposed: a repository made in the
			// meantime is released here rather than left out of the disposal.
			if (_isDisposed)
			{
				(fresh as IDisposable)?.Dispose();
				ThrowIfDisposed();
			}

			_repositories ??= [];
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

	// The repositories made, taken out under the lock: a repository asked for while the unit of work disposes is not missed.
	private object[] TakeRepositories()
	{
		lock (_repositoryLock)
		{
			if (_repositories is null)
			{
				return [];
			}

			object[] taken = [.. _repositories.Values];
			_repositories.Clear();
			return taken;
		}
	}

	/// <summary>
	/// Creates a new repository instance for the specified entity type.
	/// </summary>
	/// <typeparam name="TEntity">The entity type.</typeparam>
	/// <returns>A new repository instance.</returns>
	protected virtual IDataRepository<TEntity> CreateRepository<TEntity>()
		where TEntity : class
	{
		return new DataRepository<TEntity>(_connectionScope, _sqlServiceAccessor, _interceptor);
	}

	/// <inheritdoc />
	public virtual async Task<IDataTransaction> BeginTransactionAsync(
		IsolationLevel isolationLevel = IsolationLevel.Unspecified,
		CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();
		return await _connectionScope.BeginTransactionAsync(isolationLevel, cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public virtual IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.Unspecified)
	{
		ThrowIfDisposed();
		return _connectionScope.BeginTransaction(isolationLevel);
	}

	/// <summary>
	/// Throws if the unit of work has been disposed.
	/// </summary>
	protected void ThrowIfDisposed()
	{
		ObjectDisposedException.ThrowIf(_isDisposed, this);
	}

	/// <summary>
	/// Determines whether the specified repository instance has been disposed.
	/// </summary>
	/// <param name="repository">The repository to check.</param>
	/// <returns><see langword="true"/> if the repository is disposed; otherwise, <see langword="false"/>.</returns>
	private static bool IsDisposed(object repository) => repository is IDisposableCheck { IsDisposed: true };

	/// <inheritdoc />
	/// <remarks>
	/// Every repository is disposed even if one of them throws, and the connection scope — the thing
	/// that actually holds the database connection — is released in a <see langword="finally"/>, so a
	/// failing repository never leaks the connection. Failures are aggregated so none is silently swallowed.
	/// </remarks>
	public void Dispose()
	{
		Dispose(disposing: true);
		GC.SuppressFinalize(this);
	}

	/// <summary>
	/// Disposes the repositories and, when this unit of work created it, the connection scope (see <see cref="Dispose()"/>).
	/// </summary>
	/// <param name="disposing"><see langword="true"/> when called from <see cref="Dispose()"/>; <see langword="false"/>
	/// from <see cref="DisposeAsync"/>, once the managed resources are released asynchronously, or from a finalizer a
	/// derived class declares: only the unmanaged ones remain.</param>
	protected virtual void Dispose(bool disposing)
	{
		if (_isDisposed)
		{
			return;
		}

		_isDisposed = true;
		if (!disposing)
		{
			return;
		}

		List<Exception>? failures = null;

		try
		{
			foreach (object repo in TakeRepositories())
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

		}
		finally
		{
			// A borrowed scope belongs to its owner (the DI container); only one this unit of work created is released.
			if (_ownsConnectionScope)
			{
				_connectionScope.Dispose();
			}
		}

		ThrowIfAny(failures);
	}

	/// <inheritdoc />
	/// <remarks>See <see cref="Dispose()"/>: disposal is fail-safe and the connection scope is always released.</remarks>
	public async ValueTask DisposeAsync()
	{
		await DisposeAsyncCore().ConfigureAwait(false);
		Dispose(disposing: false);
		GC.SuppressFinalize(this);
	}

	/// <summary>
	/// Disposes the repositories and, when this unit of work created it, the connection scope, asynchronously (see
	/// <see cref="Dispose()"/>).
	/// </summary>
	/// <returns>A task that completes when the unit of work is disposed.</returns>
	protected virtual async ValueTask DisposeAsyncCore()
	{
		if (_isDisposed)
		{
			return;
		}

		_isDisposed = true;

		List<Exception>? failures = null;

		try
		{
			foreach (object repo in TakeRepositories())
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

		}
		finally
		{
			if (_ownsConnectionScope)
			{
				await _connectionScope.DisposeAsync().ConfigureAwait(false);
			}
		}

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
