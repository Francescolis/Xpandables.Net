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
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// Extension methods for working with specifications.
/// </summary>
public static class SpecificationExtensions
{
	/// <summary>
	/// Combines this specification with another using logical AND.
	/// </summary>
	/// <param name="specification">The first specification.</param>
	/// <param name="other">The specification to combine with.</param>
	/// <returns>A new specification representing the logical AND of both specifications.</returns>
	public static ISpecification<TSource> And<TSource>(this ISpecification<TSource> specification, ISpecification<TSource> other)
	{
		ArgumentNullException.ThrowIfNull(specification);
		ArgumentNullException.ThrowIfNull(other);
		return Specification.And(specification, other);
	}

	/// <summary>
	/// Combines this specification with another using logical AND with short-circuit evaluation.
	/// </summary>
	/// <param name="specification">The first specification.</param>
	/// <param name="other">The specification to combine with.</param>
	/// <returns>A new specification representing the logical AND with short-circuit evaluation.</returns>
	public static ISpecification<TSource> AndAlso<TSource>(this ISpecification<TSource> specification, ISpecification<TSource> other)
	{
		ArgumentNullException.ThrowIfNull(specification);
		ArgumentNullException.ThrowIfNull(other);
		return Specification.AndAlso(specification, other);
	}

	/// <summary>
	/// Combines this specification with another using logical OR.
	/// </summary>
	/// <param name="specification">The first specification.</param>
	/// <param name="other">The specification to combine with.</param>
	/// <returns>A new specification representing the logical OR of both specifications.</returns>
	public static ISpecification<TSource> Or<TSource>(this ISpecification<TSource> specification, ISpecification<TSource> other)
	{
		ArgumentNullException.ThrowIfNull(specification);
		ArgumentNullException.ThrowIfNull(other);
		return Specification.Or(specification, other);
	}

	/// <summary>
	/// Combines this specification with another using logical OR with short-circuit evaluation.
	/// </summary>
	/// <param name="specification">The first specification.</param>
	/// <param name="other">The specification to combine with.</param>
	/// <returns>A new specification representing the logical OR with short-circuit evaluation.</returns>
	public static ISpecification<TSource> OrElse<TSource>(this ISpecification<TSource> specification, ISpecification<TSource> other)
	{
		ArgumentNullException.ThrowIfNull(specification);
		ArgumentNullException.ThrowIfNull(other);
		return Specification.OrElse(specification, other);
	}

	/// <summary>
	/// Creates the logical negation of this specification.
	/// </summary>
	/// <returns>A new specification representing the logical NOT of the specification.</returns>
	public static ISpecification<TSource> Not<TSource>(this ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(specification);
		return Specification.Not(specification);
	}

	/// <summary>
	/// Converts an expression to a specification.
	/// </summary>
	/// <returns>A specification based on the expression.</returns>
	public static ISpecification<TSource> ToSpecification<TSource>(this Expression<Func<TSource, bool>> expression)
	{
		ArgumentNullException.ThrowIfNull(expression);
		return Specification.FromExpression(expression);
	}

	/// <summary>
	/// Applies the specification to filter a queryable collection.
	/// </summary>
	/// <param name="queryable">The queryable collection to filter.</param>
	/// <param name="specification">The specification to apply.</param>
	/// <returns>A filtered queryable collection.</returns>
	public static IQueryable<TSource> Where<TSource>(this IQueryable<TSource> queryable, ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(queryable);
		ArgumentNullException.ThrowIfNull(specification);
		return queryable.Where(specification.Expression);
	}

	/// <summary>
	/// Applies the specification to filter an enumerable collection.
	/// </summary>
	/// <param name="enumerable">The enumerable collection to filter.</param>
	/// <param name="specification">The specification to apply.</param>
	/// <returns>A filtered enumerable collection.</returns>
	public static IEnumerable<TSource> Where<TSource>(this IEnumerable<TSource> enumerable, ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(enumerable);
		ArgumentNullException.ThrowIfNull(specification);
		return enumerable.Where(specification.ToPredicate());
	}

	/// <summary>
	/// Determines whether any element in the collection satisfies the specification.
	/// </summary>
	/// <param name="enumerable">The enumerable collection to test.</param>
	/// <param name="specification">The specification to test.</param>
	/// <returns><see langword="true"/> if any element satisfies the specification; otherwise, <see langword="false"/>.</returns>
	public static bool Any<TSource>(this IEnumerable<TSource> enumerable, ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(enumerable);
		ArgumentNullException.ThrowIfNull(specification);
		return enumerable.Any(specification.ToPredicate());
	}

	/// <summary>
	/// Determines whether all elements in the collection satisfy the specification.
	/// </summary>
	/// <param name="enumerable">The enumerable collection to test.</param>
	/// <param name="specification">The specification to test.</param>
	/// <returns><see langword="true"/> if all elements satisfy the specification; otherwise, <see langword="false"/>.</returns>
	public static bool All<TSource>(this IEnumerable<TSource> enumerable, ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(enumerable);
		ArgumentNullException.ThrowIfNull(specification);
		return enumerable.All(specification.ToPredicate());
	}

	/// <summary>
	/// Returns the first element that satisfies the specification.
	/// </summary>
	/// <param name="enumerable">The enumerable collection to test.</param>
	/// <param name="specification">The specification to test.</param>
	/// <returns>The first element that satisfies the specification.</returns>
	/// <exception cref="InvalidOperationException">No element satisfies the specification.</exception>
	public static TSource First<TSource>(this IEnumerable<TSource> enumerable, ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(enumerable);
		ArgumentNullException.ThrowIfNull(specification);
		return enumerable.First(specification.ToPredicate());
	}

	/// <summary>
	/// Returns the first element that satisfies the specification, or a default value if no such element is found.
	/// </summary>
	/// <param name="enumerable">The enumerable collection to test.</param>
	/// <param name="specification">The specification to test.</param>
	/// <returns>The first element that satisfies the specification, or a default value.</returns>
	public static TSource? FirstOrDefault<TSource>(this IEnumerable<TSource> enumerable, ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(enumerable);
		ArgumentNullException.ThrowIfNull(specification);
		return enumerable.FirstOrDefault(specification.ToPredicate());
	}

	/// <summary>
	/// Returns the single element that satisfies the specification.
	/// </summary>
	/// <param name="enumerable">The enumerable collection to test.</param>
	/// <param name="specification">The specification to test.</param>
	/// <returns>The single element that satisfies the specification.</returns>
	/// <exception cref="InvalidOperationException">No element or more than one element satisfies the specification.</exception>
	[SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Named after the LINQ operator it mirrors (Enumerable.Single); renaming it would hide the correspondence.")]
	public static TSource Single<TSource>(this IEnumerable<TSource> enumerable, ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(enumerable);
		ArgumentNullException.ThrowIfNull(specification);
		return enumerable.Single(specification.ToPredicate());
	}

	/// <summary>
	/// Returns the single element that satisfies the specification, or a default value if no such element is found.
	/// </summary>
	/// <param name="enumerable">The enumerable collection to test.</param>
	/// <param name="specification">The specification to test.</param>
	/// <returns>The single element that satisfies the specification, or a default value.</returns>
	/// <exception cref="InvalidOperationException">More than one element satisfies the specification.</exception>
	public static TSource? SingleOrDefault<TSource>(this IEnumerable<TSource> enumerable, ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(enumerable);
		ArgumentNullException.ThrowIfNull(specification);
		return enumerable.SingleOrDefault(specification.ToPredicate());
	}

	/// <summary>
	/// Returns the count of elements that satisfy the specification.
	/// </summary>
	/// <param name="enumerable">The enumerable collection to test.</param>
	/// <param name="specification">The specification to test.</param>
	/// <returns>The count of elements that satisfy the specification.</returns>
	public static int Count<TSource>(this IEnumerable<TSource> enumerable, ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(enumerable);
		ArgumentNullException.ThrowIfNull(specification);
		return enumerable.Count(specification.ToPredicate());
	}

	/// <summary>
	/// Determines whether any element of the query satisfies the specification.
	/// </summary>
	/// <remarks>The specification's expression is passed to the query provider, which translates it (to SQL with
	/// Entity Framework Core): nothing is evaluated client-side.</remarks>
	/// <param name="queryable">The query to test.</param>
	/// <param name="specification">The specification to test.</param>
	/// <returns><see langword="true"/> if any element satisfies the specification; otherwise, <see langword="false"/>.</returns>
	public static bool Any<TSource>(this IQueryable<TSource> queryable, ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(queryable);
		ArgumentNullException.ThrowIfNull(specification);
		return queryable.Any(specification.Expression);
	}

	/// <summary>
	/// Determines whether all elements of the query satisfy the specification.
	/// </summary>
	/// <remarks>The specification's expression is passed to the query provider, which translates it (to SQL with
	/// Entity Framework Core): nothing is evaluated client-side.</remarks>
	/// <param name="queryable">The query to test.</param>
	/// <param name="specification">The specification to test.</param>
	/// <returns><see langword="true"/> if all elements satisfy the specification; otherwise, <see langword="false"/>.</returns>
	public static bool All<TSource>(this IQueryable<TSource> queryable, ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(queryable);
		ArgumentNullException.ThrowIfNull(specification);
		return queryable.All(specification.Expression);
	}

	/// <summary>
	/// Returns the first element of the query that satisfies the specification.
	/// </summary>
	/// <remarks>The specification's expression is passed to the query provider, which translates it (to SQL with
	/// Entity Framework Core): nothing is evaluated client-side.</remarks>
	/// <param name="queryable">The query to test.</param>
	/// <param name="specification">The specification to test.</param>
	/// <returns>The first element that satisfies the specification.</returns>
	/// <exception cref="InvalidOperationException">No element satisfies the specification.</exception>
	public static TSource First<TSource>(this IQueryable<TSource> queryable, ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(queryable);
		ArgumentNullException.ThrowIfNull(specification);
		return queryable.First(specification.Expression);
	}

	/// <summary>
	/// Returns the first element of the query that satisfies the specification, or a default value if no such element is found.
	/// </summary>
	/// <remarks>The specification's expression is passed to the query provider, which translates it (to SQL with
	/// Entity Framework Core): nothing is evaluated client-side.</remarks>
	/// <param name="queryable">The query to test.</param>
	/// <param name="specification">The specification to test.</param>
	/// <returns>The first element that satisfies the specification, or a default value.</returns>
	public static TSource? FirstOrDefault<TSource>(this IQueryable<TSource> queryable, ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(queryable);
		ArgumentNullException.ThrowIfNull(specification);
		return queryable.FirstOrDefault(specification.Expression);
	}

	/// <summary>
	/// Returns the single element of the query that satisfies the specification.
	/// </summary>
	/// <remarks>The specification's expression is passed to the query provider, which translates it (to SQL with
	/// Entity Framework Core): nothing is evaluated client-side.</remarks>
	/// <param name="queryable">The query to test.</param>
	/// <param name="specification">The specification to test.</param>
	/// <returns>The single element that satisfies the specification.</returns>
	/// <exception cref="InvalidOperationException">No element or more than one element satisfies the specification.</exception>
	[SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Named after the LINQ operator it mirrors (Queryable.Single); renaming it would hide the correspondence.")]
	public static TSource Single<TSource>(this IQueryable<TSource> queryable, ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(queryable);
		ArgumentNullException.ThrowIfNull(specification);
		return queryable.Single(specification.Expression);
	}

	/// <summary>
	/// Returns the single element of the query that satisfies the specification, or a default value if no such element is found.
	/// </summary>
	/// <remarks>The specification's expression is passed to the query provider, which translates it (to SQL with
	/// Entity Framework Core): nothing is evaluated client-side.</remarks>
	/// <param name="queryable">The query to test.</param>
	/// <param name="specification">The specification to test.</param>
	/// <returns>The single element that satisfies the specification, or a default value.</returns>
	/// <exception cref="InvalidOperationException">More than one element satisfies the specification.</exception>
	public static TSource? SingleOrDefault<TSource>(this IQueryable<TSource> queryable, ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(queryable);
		ArgumentNullException.ThrowIfNull(specification);
		return queryable.SingleOrDefault(specification.Expression);
	}

	/// <summary>
	/// Returns the number of elements of the query that satisfy the specification.
	/// </summary>
	/// <remarks>The specification's expression is passed to the query provider, which translates it (to SQL with
	/// Entity Framework Core): nothing is evaluated client-side.</remarks>
	/// <param name="queryable">The query to test.</param>
	/// <param name="specification">The specification to test.</param>
	/// <returns>The number of elements that satisfy the specification.</returns>
	public static int Count<TSource>(this IQueryable<TSource> queryable, ISpecification<TSource> specification)
	{
		ArgumentNullException.ThrowIfNull(queryable);
		ArgumentNullException.ThrowIfNull(specification);
		return queryable.Count(specification.Expression);
	}

	/// <summary>
	/// Combines multiple specifications using logical AND.
	/// </summary>
	/// <returns>A new specification representing the logical AND of all specifications.</returns>
	public static ISpecification<TSource> AllOf<TSource>(this IEnumerable<ISpecification<TSource>> specifications)
	{
		ArgumentNullException.ThrowIfNull(specifications);
		ISpecification<TSource>[] specArray = [.. specifications];
		return Specification.All(specArray);
	}

	/// <summary>
	/// Combines multiple specifications using logical OR.
	/// </summary>
	/// <returns>A new specification representing the logical OR of all specifications.</returns>
	public static ISpecification<TSource> AnyOf<TSource>(this IEnumerable<ISpecification<TSource>> specifications)
	{
		ArgumentNullException.ThrowIfNull(specifications);
		ISpecification<TSource>[] specArray = [.. specifications];
		return Specification.Any(specArray);
	}

	/// <summary>
	/// The predicate of <paramref name="specification"/>: compiled once for a <see cref="Specification{TSource}"/>,
	/// compiled on demand for any other implementation.
	/// </summary>
	private static Func<TSource, bool> ToPredicate<TSource>(this ISpecification<TSource> specification) =>
		specification is Specification<TSource> known ? known.Predicate : specification.Expression.Compile();
}
