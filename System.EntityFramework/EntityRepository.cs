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

namespace Microsoft.EntityFramework;

/// <summary>
/// Entity Framework Core implementation of the IEntityRepository interface.
/// </summary>
/// <remarks>This implementation provides Entity Framework Core specific operations for managing entities
/// in a relational database. It uses <see cref="DataContext"/> to interact with the database and supports all standard
/// repository operations including querying, adding, updating, and deleting entities asynchronously.</remarks>
/// <remarks>
/// Initializes a new instance of the <see cref="EntityRepository{TEntity}"/> class.
/// </remarks>
/// <param name="context">The Entity Framework DbContext to use for database operations.</param>
/// <exception cref="ArgumentNullException">Thrown when context is null.</exception>
/// <typeparam name="TEntity">The type of the entity to query from the data source. Must be a reference type.</typeparam>
public abstract class EntityRepository<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TEntity>(DataContext context) :
	IEntityRepository, IDataContextContextReceiver<DataContext>
	where TEntity : class
{
	private DataContext _context = context ?? throw new ArgumentNullException(nameof(context));

	/// <summary>
	/// Gets the data context used for database operations.
	/// </summary>
	/// <remarks>The context must be provided and cannot be null. It is used to manage the database connection
	/// and track changes to entities.</remarks>
	protected DataContext Context => _context;

	/// <inheritdoc />
	public void Receive(DataContext context)
	{
		ArgumentNullException.ThrowIfNull(context);
		_context = context;
	}

	/// <inheritdoc />
	public Task SaveChangesAsync(CancellationToken cancellationToken = default)
	{
		return _context.SaveChangesAsync(cancellationToken);
	}
}
