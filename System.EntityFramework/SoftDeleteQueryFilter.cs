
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
using System.Linq.Expressions;

using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

namespace Microsoft.EntityFramework;

/// <summary>
/// The query filter <see cref="DataContext"/> puts on the root of every <see cref="IEntity"/> hierarchy that maps a
/// <see cref="IEntity.DeletedOn"/> property (owned types excepted): soft-deleted rows of the hierarchy are hidden,
/// <c>ExecuteUpdate</c> and <c>ExecuteDelete</c> included.
/// </summary>
/// <remarks>Show them with <c>IgnoreQueryFilters()</c>, or drop this filter only with
/// <c>IgnoreQueryFilters([SoftDeleteQueryFilter.Name])</c>. An application's own filters on such a type must be named
/// (<c>HasQueryFilter("name", …)</c>): EF Core cannot combine an anonymous filter with named ones.</remarks>
public static class SoftDeleteQueryFilter
{
	/// <summary>The name of the soft-delete query filter.</summary>
	public const string Name = "Xpandables.SoftDelete";
}

/// <summary>
/// Adds the soft-delete query filter, <c>DeletedOn == null</c>, to the root of every <see cref="IEntity"/> hierarchy that
/// maps <see cref="IEntity.DeletedOn"/>, once the model is complete (whatever order the application configured it in).
/// </summary>
internal sealed class SoftDeleteQueryFilterConvention : IModelFinalizingConvention
{
	public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
	{
		foreach (IConventionEntityType entityType in modelBuilder.Metadata.GetEntityTypes())
		{
			if (entityType.BaseType is not null
				|| entityType.IsOwned()
				|| !typeof(IEntity).IsAssignableFrom(entityType.ClrType)
				|| entityType.FindProperty(nameof(IEntity.DeletedOn))?.PropertyInfo is not { } deletedOn)
			{
				continue;
			}

			ParameterExpression entity = Expression.Parameter(entityType.ClrType, "entity");
			LambdaExpression filter = Expression.Lambda(
				Expression.Equal(Expression.Property(entity, deletedOn), Expression.Constant(null, typeof(DateTime?))),
				entity);

			// EF Core 10 cannot combine an anonymous filter with named ones: say which type and what to do.
			if (entityType.GetDeclaredQueryFilters().Any(declared => declared.IsAnonymous))
			{
				throw new InvalidOperationException(
					$"The entity type '{entityType.DisplayName()}' has an anonymous query filter, which EF Core cannot combine with " +
					$"the named soft-delete filter '{SoftDeleteQueryFilter.Name}': name yours, HasQueryFilter(\"name\", …).");
			}

			entityType.Builder.HasQueryFilter(SoftDeleteQueryFilter.Name, filter);
		}
	}
}
