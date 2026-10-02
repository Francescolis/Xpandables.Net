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
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.EntityFramework;

/// <summary>
/// Entity Framework Core implementation of the Unit of Work pattern.
/// </summary>
/// <remarks>This implementation provides transactional support and repository management using Entity Framework Core.
/// It manages the DbContext lifecycle and ensures that all operations within a unit of work are executed within
/// the same transaction context.</remarks>
/// <remarks>
/// Initializes a new instance of the <see cref="EntityUnitOfWork{TDataContext}"/> class.
/// </remarks>
/// <param name="context">The Entity Framework DbContext to use for database operations.</param>
/// <param name="serviceProvider">service provider for dependency injection of repositories.</param>
/// <exception cref="ArgumentNullException">Thrown when context is null.</exception>
public class EntityUnitOfWork<TContext>(TContext context, IServiceProvider serviceProvider) : IEntityUnitOfWork<TContext>
	where TContext : DataContext
{
	[SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "The context is owned by the dependency injection container that created it.")]
	private readonly TContext _context = context ?? throw new ArgumentNullException(nameof(context));

	/// <summary>
	/// Gets a value indicating whether the object has been disposed.
	/// </summary>
	/// <remarks>Use this property to determine if the object is no longer usable due to disposal. Accessing
	/// members after disposal may result in exceptions or undefined behavior.</remarks>
	protected bool IsDisposed { get; set; }

	/// <inheritdoc />
	/// <remarks>A registered repository (class or interface) is resolved from the container; an unregistered class is
	/// built with its dependencies from the container, given the unit of work's context when a constructor takes it.
	/// Either way, a repository that implements <see cref="IDataContextReceiver{TDataContext}"/> receives the unit of
	/// work's context.</remarks>
	/// <exception cref="InvalidOperationException">An interface or abstract repository type is not registered.</exception>
	public virtual TRepository GetRepository<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] TRepository>()
		where TRepository : class, IEntityRepository
	{
		ThrowIfDisposed();

		TRepository? repository = serviceProvider.GetService<TRepository>();
		if (repository is null)
		{
			if (typeof(TRepository).IsInterface || typeof(TRepository).IsAbstract)
			{
				throw new InvalidOperationException(
					$"No repository is registered for {typeof(TRepository).FullName}: register it with " +
					$"services.AddXEntityRepository<{typeof(TRepository).Name}, TImplementation>().");
			}

			repository = RepositoryFactory<TRepository>.Create(serviceProvider, _context);
		}

		if (repository is IDataContextReceiver<TContext> receiver)
		{
			receiver.Receive(_context);
		}

		return repository;
	}

	/// <inheritdoc />
	public virtual async Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();

		IDbContextTransaction transaction = await _context.Database
			.BeginTransactionAsync(cancellationToken)
			.ConfigureAwait(false);

		return transaction;
	}

	/// <inheritdoc />
	public virtual IDbContextTransaction BeginTransaction()
	{
		ThrowIfDisposed();

		IDbContextTransaction transaction = _context.Database.BeginTransaction();
		return transaction;
	}

	/// <inheritdoc />
	public virtual async Task<IDbContextTransaction> UseTransactionAsync(
		DbTransaction transaction,
		CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();
		ArgumentNullException.ThrowIfNull(transaction);

		IDbContextTransaction efTransaction = await _context.Database
			.UseTransactionAsync(transaction, cancellationToken)
			.ConfigureAwait(false)
			?? throw new InvalidOperationException("Failed to use transaction.");

		return efTransaction;
	}

	/// <inheritdoc />
	public virtual IDbContextTransaction UseTransaction(DbTransaction transaction)
	{
		ThrowIfDisposed();
		ArgumentNullException.ThrowIfNull(transaction);

		IDbContextTransaction efTransaction = _context.Database.UseTransaction(transaction)
			?? throw new InvalidOperationException("Failed to use transaction.");

		return efTransaction;
	}

	/// <inheritdoc />
	public virtual Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
	{
		ThrowIfDisposed();

		// Inside the caller's transaction the save joins it, and retrying is the caller's: with a retrying strategy, EF Core
		// requires the whole transaction to run inside Database.CreateExecutionStrategy(). Otherwise the strategy runs the
		// save alone: EF Core already wraps it in a transaction, and its changes are accepted only once it succeeded, so a
		// retried attempt saves them again (the unit of work's own transaction accepted them before its commit).
		return _context.Database.CurrentTransaction is not null
			? _context.SaveChangesAsync(cancellationToken)
			: _context.Database.CreateExecutionStrategy().ExecuteAsync(
				_context,
				static (context, token) => context.SaveChangesAsync(token),
				cancellationToken);
	}

	/// <inheritdoc />
	public virtual int SaveChanges()
	{
		ThrowIfDisposed();

		return _context.Database.CurrentTransaction is not null
			? _context.SaveChanges()
			: _context.Database.CreateExecutionStrategy().Execute(_context, static context => context.SaveChanges());
	}

	/// <inheritdoc/>
	public void Dispose()
	{
		Dispose(true);
		GC.SuppressFinalize(this);
	}

	/// <summary>
	/// Protected implementation of Dispose pattern.
	/// When overridden in derived classes, this method get 
	/// called when the instance will be disposed.
	/// </summary>
	/// <param name="disposing"><see langword="true"/> to 
	/// release both managed and unmanaged resources;
	/// <see langword="false"/> to release only unmanaged resources.
	/// </param>
	/// <remarks>
	/// <list type="bulleted">
	/// <see cref="Dispose(bool)"/> executes in two distinct scenarios.
	/// <item>If <paramref name="disposing"/> equals <c>true</c>, 
	/// the method has been called directly
	/// or indirectly by a user's code. Managed and unmanaged 
	/// resources can be disposed.</item>
	/// <item>If <paramref name="disposing"/> equals <c>false</c>, 
	/// the method has been called
	/// by the runtime from inside the finalizer and you should 
	/// not reference other objects.
	/// Only unmanaged resources can be disposed.</item></list>
	/// </remarks>
	protected virtual void Dispose(bool disposing) =>
		// The context belongs to the container that created it: it is not disposed here.
		IsDisposed = true;

	/// <inheritdoc/>
	public async ValueTask DisposeAsync()
	{
		await DisposeAsync(true).ConfigureAwait(false);
		GC.SuppressFinalize(this);
	}

	/// <summary>
	/// Asynchronously releases the unmanaged resources used by the object and, optionally, releases the managed
	/// resources.
	/// </summary>
	/// <remarks>This method is intended to be called by derived classes to implement asynchronous resource
	/// cleanup. If disposing is true, both managed and unmanaged resources are released; otherwise, only unmanaged
	/// resources are released. Multiple calls to this method have no effect after the object has been
	/// disposed.</remarks>
	/// <param name="disposing">true to release both managed and unmanaged resources; false to release only unmanaged resources.</param>
	/// <returns>A ValueTask that represents the asynchronous dispose operation.</returns>
	protected virtual ValueTask DisposeAsync(bool disposing)
	{
		// The context belongs to the container that created it: it is not disposed here.
		IsDisposed = true;
		return ValueTask.CompletedTask;
	}

	/// <summary>
	/// Throws an ObjectDisposedException if the unit of work has been disposed.
	/// </summary>
	private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(IsDisposed, this);

	/// <summary>The constructor of an unregistered repository, looked up once per repository type: one that takes the
	/// context if there is one, otherwise one whose parameters all come from the container.</summary>
	private static class RepositoryFactory<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TRepository>
		where TRepository : class
	{
		private static readonly (ObjectFactory Factory, bool TakesContext) s_factory = CreateFactory();

		internal static TRepository Create(IServiceProvider services, TContext context) =>
			(TRepository)(s_factory.TakesContext
				? s_factory.Factory(services, [context])
				: s_factory.Factory(services, null));

		private static (ObjectFactory, bool) CreateFactory()
		{
			try
			{
				return (ActivatorUtilities.CreateFactory(typeof(TRepository), [typeof(TContext)]), true);
			}
			catch (InvalidOperationException)
			{
				// No constructor takes the context: it is received after construction (IDataContextReceiver).
				return (ActivatorUtilities.CreateFactory(typeof(TRepository), []), false);
			}
		}
	}
}
