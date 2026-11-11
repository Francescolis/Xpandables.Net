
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
/// <see cref="IEntity.UpdatedOn"/>, and a removed one whose type has the <see cref="SoftDeleteQueryFilter"/> (an
/// <see cref="IEntity"/> hierarchy root mapping <see cref="IEntity.DeletedOn"/>) is soft-deleted: only its
/// <see cref="IEntity.DeletedOn"/> is written, its dependents are untouched (the cascade timing is
/// <see cref="CascadeTiming.OnSaveChanges"/>), it leaves the context once saved, and the filter hides it from queries.
/// To delete rows, use <c>IgnoreQueryFilters([SoftDeleteQueryFilter.Name]).ExecuteDelete()</c>. The stamps are the
/// UTC time of the context's <see cref="TimeProvider"/>.</remarks>
public class DataContext : DbContext
{
	private readonly TimeProvider _clock;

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
	}

	/// <summary>  
	/// Initializes a new instance of the <see cref="DataContext"/> class 
	/// using the specified options.  
	/// </summary>  
	/// <param name="options">The options to be used by a 
	/// <see cref="DbContext"/>.</param>  
	/// <param name="timeProvider">The clock of the <see cref="IEntity"/> stamps; <see cref="TimeProvider.System"/> when
	/// <see langword="null"/>. A pooled context (<c>AddDbContextPool</c>) has one constructor taking only its options: it
	/// passes its clock here itself.</param>
	[RequiresDynamicCode("The context requires dynamic code generation.")]
	[RequiresUnreferencedCode("The context may be trimmed.")]
	protected DataContext(DbContextOptions options, TimeProvider? timeProvider = null) : base(options)
	{
		_clock = timeProvider ?? TimeProvider.System;

		// Soft delete turns a Deleted entry back into an update when saving: a cascade applied as soon as Remove() is
		// called (EF Core's default) would already have nulled the foreign keys of the dependents of an entity that stays.
		ChangeTracker.CascadeDeleteTiming = CascadeTiming.OnSaveChanges;
	}

	/// <inheritdoc />
	/// <remarks>Stamps the <see cref="IEntity"/> entries first, and detaches the soft-deleted ones once saved (see
	/// <see cref="DataContext"/>).</remarks>
	public override int SaveChanges(bool acceptAllChangesOnSuccess)
	{
		List<EntityEntry<IEntity>>? softDeleted = StampEntities();
		int result = base.SaveChanges(acceptAllChangesOnSuccess);
		Detach(softDeleted, acceptAllChangesOnSuccess);
		return result;
	}

	/// <inheritdoc />
	/// <remarks>Stamps the <see cref="IEntity"/> entries first, and detaches the soft-deleted ones once saved (see
	/// <see cref="DataContext"/>).</remarks>
	public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
	{
		List<EntityEntry<IEntity>>? softDeleted = StampEntities();
		int result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken).ConfigureAwait(false);
		Detach(softDeleted, acceptAllChangesOnSuccess);
		return result;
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
	private List<EntityEntry<IEntity>>? StampEntities()
	{
		DateTime now = _clock.GetUtcNow().UtcDateTime;
		List<EntityEntry<IEntity>>? softDeleted = null;

		// A snapshot: the loop moves Deleted entries to Unchanged, which the live enumeration would revisit.
		foreach (EntityEntry<IEntity> entry in ChangeTracker.Entries<IEntity>().ToList())
		{
			switch (entry.State)
			{
				case EntityState.Added:
					entry.Entity.CreatedOn = now;
					break;
				case EntityState.Modified:
					// A disconnected Update() marks every property modified: the creation stamp the entity holds (often the
					// default) must not overwrite the stored one.
					if (entry.Metadata.FindProperty(nameof(IEntity.CreatedOn)) is not null)
					{
						entry.Property(nameof(IEntity.CreatedOn)).IsModified = false;
					}

					// Only the stamp is added: with change detection off, the entity's other undetected changes stay the
					// caller's to mark.
					if (!IsSoftDeleting(entry))
					{
						entry.Entity.UpdatedOn = now;
						if (entry.Metadata.FindProperty(nameof(IEntity.UpdatedOn)) is not null)
						{
							entry.Property(nameof(IEntity.UpdatedOn)).IsModified = true;
						}
					}

					break;
				case EntityState.Deleted when IsSoftDeletable(entry):
					// Only DeletedOn is written: the other columns of a stub removed without being loaded are kept, and a
					// concurrency token is still checked against its original value.
					entry.State = EntityState.Unchanged;
					entry.Entity.DeletedOn = now;
					entry.Property(nameof(IEntity.DeletedOn)).IsModified = true;
					(softDeleted ??= []).Add(entry);
					break;
			}
		}

		return softDeleted;
	}

	/// <summary>The types the soft-delete filter hides (the filter sits on the root of their hierarchy): a removed row of
	/// any other type would reappear in queries, so it is deleted.</summary>
	private static bool IsSoftDeletable(EntityEntry entry) =>
		entry.Metadata.GetRootType().FindDeclaredQueryFilter(SoftDeleteQueryFilter.Name) is not null;

	/// <summary>A soft delete (a <see cref="IEntity.DeletedOn"/> going from null to a value), still Modified when saved
	/// without accepting its changes: it is not an update. <c>Update()</c> marks every property modified without
	/// changing it, so the values decide, not the flag.</summary>
	private static bool IsSoftDeleting(EntityEntry<IEntity> entry) =>
		entry.Entity.DeletedOn is not null
		&& entry.Metadata.FindProperty(nameof(IEntity.DeletedOn)) is not null
		&& entry.Property(nameof(IEntity.DeletedOn)).OriginalValue is null;

	/// <summary>A soft-deleted entity leaves the context once saved, as a deleted one does: <c>Find</c>, <c>Local</c> and
	/// loaded navigations do not return it afterwards. Saved without accepting the changes, it stays tracked.</summary>
	private static void Detach(List<EntityEntry<IEntity>>? softDeleted, bool acceptAllChangesOnSuccess)
	{
		if (softDeleted is null || !acceptAllChangesOnSuccess)
		{
			return;
		}

		foreach (EntityEntry<IEntity> entry in softDeleted)
		{
			entry.State = EntityState.Detached;
		}
	}
}
