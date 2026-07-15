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
namespace Microsoft.EntityFramework;

/// <summary>
/// Entity Framework Core implementation of the IEntityRepository interface.
/// </summary>
/// <remarks>This implementation provides Entity Framework Core specific operations for managing entities
/// in a relational database. It uses <see cref="DataContext"/> to interact with the database and supports all standard
/// repository operations including querying, adding, updating, and deleting entities asynchronously.</remarks>
/// <remarks>
/// Initializes a new instance of the <see cref="EntityRepository"/> class.
/// </remarks>
/// <exception cref="ArgumentNullException">Thrown when context is null.</exception>
public abstract class EntityRepository : IEntityRepository, IDataContextReceiver<DataContext>
{
	private DataContext? _context;

	/// <summary>
	/// Initializes a new instance of the <see cref="EntityRepository"/> class.
	/// </summary>
	protected EntityRepository() { }

	/// <summary>
	/// Initializes a new instance of the <see cref="EntityRepository"/> class.
	/// </summary>
	/// <param name="context">The data context.</param>
	/// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
	protected EntityRepository(DataContext context)
	{
		_context = context ?? throw new ArgumentNullException(nameof(context));
	}

	/// <summary>
	/// Gets the data context used for database operations.
	/// </summary>
	/// <remarks>The context must be provided and cannot be null. It is used to manage the database connection
	/// and track changes to entities.</remarks>
	protected DataContext Context => _context ?? throw new InvalidOperationException("Data context has not been initialized.");

	/// <inheritdoc />
	public void Receive(DataContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		_context = context;
	}

	/// <inheritdoc />
	public Task SaveChangesAsync(CancellationToken cancellationToken = default)
	{
		return Context.SaveChangesAsync(cancellationToken);
	}
}

/// <summary>
/// Provides a generic base class for entity repositories with strongly-typed data context access.
/// </summary>
/// <typeparam name="TContext">The type of data context. Must derive from <see cref="DataContext"/>.</typeparam>
public abstract class EntityRepository<TContext> : EntityRepository, IDataContextReceiver<TContext>
	where TContext : DataContext
{
	/// <summary>
	/// Initializes a new instance of the <see cref="EntityRepository{TContext}"/> class.
	/// </summary>
	protected EntityRepository() { }

	/// <summary>
	/// Initializes a new instance of the <see cref="EntityRepository{TContext}"/> class.
	/// </summary>
	/// <param name="context">The data context.</param>
	/// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
	protected EntityRepository(TContext context) : base(context) { }

	/// <summary>
	/// Gets the data context used for database operations.
	/// </summary>
	protected new TContext Context => (TContext)base.Context;

	/// <inheritdoc />
	public void Receive(TContext context) => base.Receive(context);
}
