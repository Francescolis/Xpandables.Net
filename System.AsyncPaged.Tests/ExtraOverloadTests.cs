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
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Spec 3.3: the EXTRA overloads that duplicate a BCL-mirroring overload are kept (binary compatibility),
/// hidden from IntelliSense, and forward to the aligned overload, so they behave exactly like it.
/// </summary>
public sealed class ExtraOverloadTests
{
	private static IAsyncPagedEnumerable<T> Paged<T>(params T[] items) =>
		items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

	[Fact]
	public void Extra_Forwarders_AreHiddenFromIntelliSense()
	{
		List<MethodInfo> hidden = [.. HiddenMethods(
			typeof(SetExtensions), typeof(GroupingExtensions), typeof(JoinExtensions),
			typeof(OrderingExtensions), typeof(PaginationExtensions))];

		Assert.Equal(
			[
				"GroupingExtensions.GroupBy/2", "GroupingExtensions.GroupBy/3", "GroupingExtensions.GroupBy/3",
				"JoinExtensions.GroupJoin/5", "JoinExtensions.Join/5",
				"OrderingExtensions.Order/1", "OrderingExtensions.OrderBy/2", "OrderingExtensions.OrderByDescending/2",
				"OrderingExtensions.OrderDescending/1", "OrderingExtensions.ThenBy/2", "OrderingExtensions.ThenByDescending/2",
				"PaginationExtensions.SkipWhile/2", "PaginationExtensions.TakeWhile/2", "PaginationExtensions.Where/2",
				"SetExtensions.Distinct/1", "SetExtensions.DistinctBy/2", "SetExtensions.Except/2",
				"SetExtensions.Intersect/2", "SetExtensions.Union/2",
			],
			hidden.Select(Describe).Order(StringComparer.Ordinal));

		// The hidden overloads are the comparer-less EXTRA ones, never the aligned (comparer = null) ones,
		// and the hidden Where/TakeWhile/SkipWhile are the Func<T, ValueTask<bool>> ones.
		Assert.All(hidden, method => Assert.DoesNotContain(method.GetParameters(), parameter => parameter.Name == "comparer"));
		Assert.All(
			hidden.Where(method => method.DeclaringType == typeof(PaginationExtensions)),
			method => Assert.Equal(
				typeof(Func<,>).MakeGenericType(method.GetGenericArguments()[0], typeof(ValueTask<bool>)),
				method.GetParameters()[1].ParameterType));
	}

	[Fact]
	public async Task Extra_GroupBy_NullKeyFormsItsOwnGroup()
	{
		List<IGrouping<string?, string?>> groups = await Paged<string?>("a", null, "a").GroupBy(s => s).ToListAsync();

		Assert.Equal(["a", null], groups.Select(group => group.Key));
		Assert.Equal([null], groups[1]);
	}

	[Fact]
	public async Task Extra_Join_NullKeysNeverMatch()
	{
		IAsyncEnumerable<string?> inner = new string?[] { "a", null }.ToAsyncEnumerable();

		List<string> rows = await Paged<string?>("a", null)
			.Join(inner, o => o, i => i, (o, i) => $"{o}{i}")
			.ToListAsync();

		Assert.Equal(["aa"], rows);
	}

	[Fact]
	public async Task Extra_Except_EmptyFirstNeverEnumeratesOther()
	{
		bool started = false;

		async IAsyncEnumerable<int> Other()
		{
			started = true;
			await Task.Yield();
			yield return 1;
		}

		Assert.Empty(await Paged<int>().Except(Other()).ToListAsync());
		Assert.False(started);
	}

	[Fact]
	public async Task Extra_OrderBy_EvaluatesTheKeyOncePerElement()
	{
		int calls = 0;

		List<int> ordered = await Paged(3, 1, 2, 6, 5, 4).OrderBy(x => { calls++; return x; }).ToListAsync();

		Assert.Equal([1, 2, 3, 4, 5, 6], ordered);
		Assert.Equal(6, calls);
	}

	[Fact]
	public async Task Extra_ValueTaskPredicates_FilterLikeTheCancellationAwareOverloads()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2, 3, 4, 1);
		Func<int, ValueTask<bool>> small = x => ValueTask.FromResult(x < 3);

		Assert.Equal([1, 2, 1], await source.Where(small).ToListAsync());
		Assert.Equal([1, 2], await source.TakeWhile(small).ToListAsync());
		Assert.Equal([3, 4, 1], await source.SkipWhile(small).ToListAsync());
		Assert.Equal("predicate", Assert.Throws<ArgumentNullException>(() => source.Where((Func<int, ValueTask<bool>>)null!)).ParamName);
	}

	[Fact]
	public async Task Extra_ValueTaskPredicates_DisposeTheirSource()
	{
		Func<int, ValueTask<bool>> any = _ => ValueTask.FromResult(true);
		Func<IAsyncPagedEnumerable<int>, IAsyncDisposable>[] operators =
		[
			s => s.Where(any),
			s => s.TakeWhile(any),
			s => s.SkipWhile(any),
		];

		foreach (Func<IAsyncPagedEnumerable<int>, IAsyncDisposable> apply in operators)
		{
			var source = new DisposalCountingSource(1, 2);

			await apply(source).DisposeAsync();

			Assert.Equal(1, source.DisposeCount);
		}
	}

	[Fact]
	public void Extra_SetAndJoinForwarders_KeepTheirOwnParameterNames()
	{
		IAsyncPagedEnumerable<int> source = Paged(1);
		IAsyncPagedEnumerable<int> none = null!;

		Assert.Equal("other", Assert.Throws<ArgumentNullException>(() => source.Union(null!)).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => none.Except(source)).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(
			() => none.Join(source, x => x, x => x, (x, y) => x + y)).ParamName);
	}

	[Fact]
	public void Extra_StrategyAliases_AreHiddenFromIntelliSense()
	{
		Assert.Equal(
			["WithNoStrategy", "WithPerItemStrategy", "WithPerPageStrategy"],
			HiddenMethods(typeof(IAsyncPagedEnumerableStrategyExtensions)).Select(method => method.Name).Order(StringComparer.Ordinal));
	}

	[Fact]
	public void Extra_WithPagination_NameItsReceiverSource()
	{
		IAsyncPagedEnumerable<int> none = null!;

		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => none.WithManualPagination()).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => none.WithPageAwarePagination()).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => none.WithItemAwarePagination()).ParamName);
	}

	private static IEnumerable<MethodInfo> HiddenMethods(params Type[] types) =>
		types.SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
			.Where(method => method.GetCustomAttribute<EditorBrowsableAttribute>() is { State: EditorBrowsableState.Never });

	private static string Describe(MethodInfo method) =>
		$"{method.DeclaringType!.Name}.{method.Name}/{method.GetParameters().Length}";

	private sealed class DisposalCountingSource(params int[] items) : IAsyncPagedEnumerable<int>
	{
		private readonly IAsyncPagedEnumerable<int> _inner = items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

		public int DisposeCount { get; private set; }

		public IAsyncPagedEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
			_inner.GetAsyncEnumerator(cancellationToken);

		public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
			_inner.GetPaginationAsync(cancellationToken);

		public IAsyncPagedEnumerable<int> WithStrategy(PaginationStrategy strategy) => _inner.WithStrategy(strategy);

		public ValueTask DisposeAsync()
		{
			DisposeCount++;
			return ValueTask.CompletedTask;
		}
	}
}
