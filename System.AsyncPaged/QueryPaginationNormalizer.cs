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
using System.Linq.Expressions;
using System.Reflection;

namespace System.Collections.Generic;

/// <summary>
/// Provides utility methods for analyzing and manipulating LINQ queryable sequences with respect to Skip and Take
/// (pagination) operations.
/// </summary>
/// <remarks>Use this class to extract, remove, or normalize pagination operators from LINQ queries. These methods
/// are useful for scenarios such as inspecting paging parameters, removing pagination for total count queries, or
/// reapplying different paging logic. All methods require non-null queryable arguments and do not execute the queries;
/// they operate on the expression trees.</remarks>
public static class QueryPaginationNormalizer
{
	private static readonly MethodInfo s_skipMethod = ((MethodCallExpression)
		((Expression<Func<IQueryable<int>, IQueryable<int>>>)(q => q.Skip(0))).Body)
		.Method.GetGenericMethodDefinition();

	private static readonly MethodInfo s_takeMethod = ((MethodCallExpression)
		((Expression<Func<IQueryable<int>, IQueryable<int>>>)(q => q.Take(0))).Body)
		.Method.GetGenericMethodDefinition();

	private static readonly MethodInfo s_selectMethod = ((MethodCallExpression)
		((Expression<Func<IQueryable<int>, IQueryable<int>>>)(q => q.Select(x => x))).Body)
		.Method.GetGenericMethodDefinition();

	private static readonly MethodInfo s_castMethod = ((MethodCallExpression)
		((Expression<Func<IQueryable<int>, IQueryable<int>>>)(q => q.Cast<int>())).Body)
		.Method.GetGenericMethodDefinition();

	/// <summary>
	/// Normalizes the specified queryable by extracting and removing any Skip and Take operations, returning the
	/// modified queryable and the corresponding skip and take values.
	/// </summary>
	/// <remarks>This method is useful for scenarios where you need to analyze or manipulate the paging
	/// operations (Skip/Take) applied to a queryable sequence. The returned queryable will have any Skip and Take
	/// operations removed, allowing further composition or inspection. The skip and take values are extracted from the
	/// original queryable, if present.
	/// <para>Only the page at the top of the query is read and removed; see
	/// <see cref="ExtractSkipTake{T}(IQueryable{T})"/>.</para></remarks>
	/// <typeparam name="T">The type of the elements in the source queryable.</typeparam>
	/// <param name="queryable">The source queryable to normalize. Cannot be null.</param>
	/// <returns>A tuple containing the normalized queryable, the skip value if present, and the take value if present. If no
	/// Skip or Take operations are found, the corresponding values will be null.</returns>
	public static (IQueryable<T> Queryable, int? Skip, int? Take) Normalize<T>(IQueryable<T> queryable)
	{
		(IQueryable<T> newQueryable, int? skip, int? take, _) = NormalizePage(queryable);
		return (newQueryable, skip, take);
	}

	// Normalize, and whether every count of the page was read: false when a page operator's count is not a constant, so
	// the reported Skip or Take is missing although the query has one.
	internal static (IQueryable<T> Queryable, int? Skip, int? Take, bool Readable) NormalizePage<T>(IQueryable<T> queryable)
	{
		ArgumentNullException.ThrowIfNull(queryable);

		(Expression expression, int? skip, int? take, bool readable) = StripPage(queryable.Expression);
		IQueryable<T> newQueryable = ReferenceEquals(expression, queryable.Expression)
			? queryable
			: queryable.Provider.CreateQuery<T>(expression);
		return (newQueryable, skip, take, readable);
	}

	/// <summary>
	/// Extracts the values of the Skip and Take operations from the specified LINQ query, if present.
	/// </summary>
	/// <remarks>This method inspects the query expression tree to determine if Skip and Take operations have
	/// been applied. It does not execute the query or modify its behavior.
	/// <para>The page is the <c>Queryable.Take(int)</c> and <c>Queryable.Skip(int)</c> at the top of the query,
	/// <c>Take(Skip(source))</c>, <c>Skip(source)</c> or <c>Take(source)</c>, seen through the operators that keep the rows
	/// above it and between its <c>Take</c> and its <c>Skip</c>: <c>Queryable.Select</c> (not indexed), <c>Queryable.Cast</c>
	/// and EF Core's <c>AsNoTracking</c>, <c>AsNoTrackingWithIdentityResolution</c>, <c>AsTracking</c>, <c>Include</c>,
	/// <c>ThenInclude</c>, <c>TagWith</c>, <c>TagWithCallSite</c>, <c>AsSplitQuery</c>, <c>AsSingleQuery</c>,
	/// <c>IgnoreQueryFilters</c> and <c>IgnoreAutoIncludes</c>. Any other operator, a provider's own included, ends the
	/// search. Any other <c>Skip</c> or <c>Take</c> (below a <c>Where</c>, an ordering, another page or an operator not in
	/// that list, inside a predicate, in a join's inner sequence or a second sequence) belongs to the query the page applies
	/// to; a page below a <c>Where</c> is no page.
	/// <c>Take(Range)</c>, <c>SkipLast</c>, <c>TakeLast</c>, <c>SkipWhile</c> and <c>TakeWhile</c> are not recognised. A
	/// count is read only from a constant (which is what <c>Queryable.Skip</c> and <c>Queryable.Take</c> produce); a page
	/// call with any other count expression is removed but contributes no value.</para>
	/// <para>The values are the ones <see cref="Normalize{T}(IQueryable{T})"/> returns; call
	/// <see cref="Normalize{T}(IQueryable{T})"/> to get them together with the query without its page in one
	/// pass.</para></remarks>
	/// <typeparam name="T">The type of the elements in the source queryable.</typeparam>
	/// <param name="queryable">The LINQ queryable to analyze for Skip and Take operations. Cannot be null.</param>
	/// <returns>A tuple containing the number of elements to skip and take, respectively, as specified in the query. If a Skip
	/// or Take operation is not present, the corresponding value will be null.</returns>
	public static (int? Skip, int? Take) ExtractSkipTake<T>(IQueryable<T> queryable)
	{
		ArgumentNullException.ThrowIfNull(queryable);

		(_, int? skip, int? take, _) = StripPage(queryable.Expression);
		return (skip, take);
	}

	/// <summary>
	/// Returns a queryable sequence with any Skip or Take operations removed from the query expression.
	/// </summary>
	/// <remarks>Use this method to obtain the underlying query without pagination operators, which may be
	/// useful for scenarios such as counting total items or reapplying different paging logic.
	/// <para>It removes the page of the query (see <see cref="ExtractSkipTake{T}(IQueryable{T})"/>), including a count
	/// that is not a constant; every other <c>Skip</c> or <c>Take</c> is kept. The result is the query
	/// <see cref="Normalize{T}(IQueryable{T})"/> returns.</para></remarks>
	/// <typeparam name="T">The type of the elements in the source sequence.</typeparam>
	/// <param name="queryable">The source queryable sequence from which Skip and Take operations will be removed. Cannot be null.</param>
	/// <returns>An <see cref="IQueryable{T}"/> representing the original sequence without Skip or Take operations applied.</returns>
	public static IQueryable<T> RemoveSkipTake<T>(IQueryable<T> queryable)
	{
		ArgumentNullException.ThrowIfNull(queryable);

		return Normalize(queryable).Queryable;
	}

	// The page is the Take and Skip at the top of the query, Take(Skip(source)), Skip(source) or Take(source), seen through
	// the operators that keep the rows (KeepsTheRows) above it and between its Take and its Skip.
	// Any other Skip or Take (below a Where, an ordering or another page, inside a predicate, in a join's inner sequence)
	// belongs to the query the page applies to and stays. The expression is returned as is when there is no page.
	// Readable is false when a page operator's count is not a constant: the operator is removed, its count not reported.
	private static (Expression Expression, int? Skip, int? Take, bool Readable) StripPage(Expression expression)
	{
		if (expression is not MethodCallExpression { Object: null, Method.IsGenericMethod: true, Arguments.Count: > 0 } call
			|| !typeof(IQueryable).IsAssignableFrom(call.Arguments[0].Type))
		{
			return (expression, null, null, true);
		}

		MethodInfo definition = call.Method.GetGenericMethodDefinition();

		if (definition == s_takeMethod)
		{
			int? take = ExtractConstantInt(call.Arguments[1]);
			if (StripSkip(call.Arguments[0]) is { } page)
			{
				return (page.Expression, page.Skip, take, page.Skip is not null && take is not null);
			}

			return (call.Arguments[0], null, take, take is not null);
		}

		if (definition == s_skipMethod)
		{
			int? skip = ExtractConstantInt(call.Arguments[1]);
			return (call.Arguments[0], skip, null, skip is not null);
		}

		if (!KeepsTheRows(call, definition))
		{
			return (expression, null, null, true);
		}

		(Expression source, int? sourceSkip, int? sourceTake, bool readable) = StripPage(call.Arguments[0]);
		return ReferenceEquals(source, call.Arguments[0])
			? (expression, null, null, true)
			: (call.Update(null, [source, .. call.Arguments.Skip(1)]), sourceSkip, sourceTake, readable);
	}

	// The Skip of a Take's page: the Skip below it, seen through the operators that keep the rows (Take(Select(Skip(source)))
	// is the page Skip, Take of Select(source)). Null when there is none; the expression returned is the one without it.
	private static (Expression Expression, int? Skip)? StripSkip(Expression expression)
	{
		if (expression is not MethodCallExpression { Object: null, Method.IsGenericMethod: true, Arguments.Count: > 0 } call
			|| !typeof(IQueryable).IsAssignableFrom(call.Arguments[0].Type))
		{
			return null;
		}

		MethodInfo definition = call.Method.GetGenericMethodDefinition();
		if (definition == s_skipMethod)
		{
			return (call.Arguments[0], ExtractConstantInt(call.Arguments[1]));
		}

		if (!KeepsTheRows(call, definition) || StripSkip(call.Arguments[0]) is not { } below)
		{
			return null;
		}

		return (call.Update(null, [below.Expression, .. call.Arguments.Skip(1)]), below.Skip);
	}

	// A closed list of the operators known to keep every row, in order: the page below one of them is the page of the
	// query. Any other operator (a Where, an ordering, a provider's filter such as Dynamic LINQ's) ends the walk. EF Core's
	// operators are matched by name: this assembly does not reference EF Core.
	private static bool KeepsTheRows(MethodCallExpression call, MethodInfo definition)
	{
		if (call.Method.DeclaringType == typeof(Queryable))
		{
			return definition == s_selectMethod || definition == s_castMethod;
		}

		return call.Method.DeclaringType?.FullName switch
		{
			"Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions" => call.Method.Name
				is "AsNoTracking" or "AsNoTrackingWithIdentityResolution" or "AsTracking" or "Include" or "ThenInclude"
				or "TagWith" or "TagWithCallSite" or "IgnoreQueryFilters" or "IgnoreAutoIncludes",
			"Microsoft.EntityFrameworkCore.RelationalQueryableExtensions" => call.Method.Name is "AsSplitQuery" or "AsSingleQuery",
			_ => false
		};
	}

	private static int? ExtractConstantInt(Expression expression) =>
		expression switch
		{
			ConstantExpression { Value: int value } => value,
			UnaryExpression
			{
				NodeType: ExpressionType.Convert,
				Operand: ConstantExpression { Value: int convertValue }
			} => convertValue,
			_ => null
		};
}

