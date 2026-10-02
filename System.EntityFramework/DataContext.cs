
/*******************************************************************************
 * Copyright (C) 2024 Kamersoft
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

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Microsoft.EntityFramework;

/// <summary>
/// Represents a custom database context that extends <see cref="DbContext"/> to manage entity tracking and state
/// changes.
/// </summary>
/// <remarks>When saving, an added <see cref="IEntity"/> gets <see cref="IEntity.CreatedOn"/>, a modified one
/// <see cref="IEntity.UpdatedOn"/>, and a removed one whose type maps <see cref="IEntity.DeletedOn"/> is soft-deleted:
/// only its <see cref="IEntity.DeletedOn"/> is written, its dependents are untouched (the cascade timing is
/// <see cref="CascadeTiming.OnSaveChanges"/>), and the <see cref="SoftDeleteQueryFilter"/> hides it from queries.
/// Use <c>ExecuteDelete()</c> to delete rows.</remarks>
public class DataContext : DbContext
{
	/// <summary>
	/// Initializes a new instance of the <see cref="DataContext"/> class with default options.
	/// </summary>
	/// <remarks>This constructor is useful for scenarios where no specific <see cref="DbContextOptions"/> are
	/// provided. It initializes the context with default settings, which may be suitable for simple use cases or
	/// testing. The <see cref="DbContext.OnConfiguring(DbContextOptionsBuilder)"/> method will be called to configure 
	/// the database (and other options) to be used for this context.</remarks>
	[RequiresDynamicCode("The context requires dynamic code generation.")]
	[RequiresUnreferencedCode("The context may be trimmed.")]
	protected DataContext() : this(new DbContextOptions<DataContext>())
	{
		// Default constructor initializes the context with default options.
		// This is useful for scenarios where no specific options are provided.
	}

	/// <summary>  
	/// Initializes a new instance of the <see cref="DataContext"/> class 
	/// using the specified options.  
	/// </summary>  
	/// <param name="options">The options to be used by a 
	/// <see cref="DbContext"/>.</param>  
	[RequiresDynamicCode("The context requires dynamic code generation.")]
	[RequiresUnreferencedCode("The context may be trimmed.")]
	protected DataContext(DbContextOptions options) : base(options)
	{
		// Soft delete turns a Deleted entry back into an update when saving: a cascade applied as soon as Remove() is
		// called (EF Core's default) would already have nulled the foreign keys of the dependents of an entity that stays.
		ChangeTracker.CascadeDeleteTiming = CascadeTiming.OnSaveChanges;
	}

	/// <inheritdoc />
	/// <remarks>Stamps the <see cref="IEntity"/> entries first (see <see cref="DataContext"/>).</remarks>
	public override int SaveChanges(bool acceptAllChangesOnSuccess)
	{
		StampEntities();
		return base.SaveChanges(acceptAllChangesOnSuccess);
	}

	/// <inheritdoc />
	/// <remarks>Stamps the <see cref="IEntity"/> entries first (see <see cref="DataContext"/>).</remarks>
	public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
	{
		StampEntities();
		return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
	}

	/// <inheritdoc />
	/// <remarks>Adds the soft-delete query filter (<see cref="SoftDeleteQueryFilter"/>). An override must call this
	/// method.</remarks>
	protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
	{
		ArgumentNullException.ThrowIfNull(configurationBuilder);

		configurationBuilder.Conventions.Add(static _ => new SoftDeleteQueryFilterConvention());
		base.ConfigureConventions(configurationBuilder);
	}

	// ponytail: Entries() detects changes, then EF Core's save detects again; disabling detection around the base call
	// would break SavingChanges handlers that modify entities.
	private void StampEntities()
	{
		DateTime now = DateTime.UtcNow;

		foreach (EntityEntry<IEntity> entry in ChangeTracker.Entries<IEntity>())
		{
			switch (entry.State)
			{
				case EntityState.Added:
					entry.Entity.CreatedOn = now;
					break;
				case EntityState.Modified:
					entry.Entity.UpdatedOn = now;
					entry.DetectChanges();
					break;
				case EntityState.Deleted when entry.Metadata.FindProperty(nameof(IEntity.DeletedOn)) is not null:
					// Only DeletedOn is written: the other columns of a stub removed without being loaded are kept, and a
					// concurrency token is still checked against its original value.
					entry.State = EntityState.Unchanged;
					entry.Entity.DeletedOn = now;
					entry.Property(nameof(IEntity.DeletedOn)).IsModified = true;
					break;
			}
		}
	}
}
