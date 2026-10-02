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
/// The paged operators mirror <see cref="AsyncEnumerable"/> and hide nothing: a call without a comparer binds to the
/// paged overload (its <c>comparer</c> left <see langword="null"/>) and behaves like the BCL one.
/// </summary>
public sealed class AlignedOverloadBindingTests
{
	private static IAsyncPagedEnumerable<T> Paged<T>(params T[] items) =>
		items.ToAsyncEnumerable().ToAsyncPagedEnumerable();

	[Fact]
	public void Library_HidesNoPublicMember()
	{
		IEnumerable<string> hidden = typeof(IAsyncPagedEnumerable<>).Assembly.GetExportedTypes()
			.SelectMany(type => type.GetMembers(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
			.Where(member => member.GetCustomAttribute<EditorBrowsableAttribute>() is { State: EditorBrowsableState.Never })
			.Select(member => $"{member.DeclaringType!.Name}.{member.Name}");

		Assert.Empty(hidden);
		Assert.Equal(["ItemAware", "Manual", "PageAware"], Enum.GetNames<PaginationStrategy>().Order(StringComparer.Ordinal));
	}

	[Fact] // each assignment compiles only when the call binds to the paged overload
	public void ComparerLessCalls_StayPaged()
	{
		IAsyncPagedEnumerable<int> source = Paged(1, 2);
		IAsyncEnumerable<int> other = Paged(2, 3);

		IAsyncPagedEnumerable<int>[] sets =
			[source.Distinct(), source.DistinctBy(x => x), source.Union(other), source.Intersect(other), source.Except(other)];
		IAsyncPagedEnumerable<IGrouping<int, int>> groups = source.GroupBy(x => x);
		IAsyncPagedEnumerable<IGrouping<int, long>> projected = source.GroupBy(x => x, x => (long)x);
		IAsyncPagedEnumerable<int> keys = source.GroupBy(x => x, (key, _) => key);
		IAsyncPagedEnumerable<int> joined = source.Join(other, x => x, y => y, (x, y) => x + y);
		IAsyncPagedEnumerable<int> groupJoined = source.GroupJoin(other, x => x, y => y, (x, _) => x);
		IOrderedAsyncPagedEnumerable<int>[] orders =
		[
			source.Order(), source.OrderDescending(), source.OrderBy(x => x), source.OrderByDescending(x => x),
			source.Order().ThenBy(x => x), source.Order().ThenByDescending(x => x),
		];

		Assert.All<object>([.. sets, groups, projected, keys, joined, groupJoined, .. orders], Assert.NotNull);
	}

	[Fact]
	public async Task GroupBy_NullKeyFormsItsOwnGroup()
	{
		List<IGrouping<string?, string?>> groups = await Paged<string?>("a", null, "a").GroupBy(s => s).ToListAsync();

		Assert.Equal(["a", null], groups.Select(group => group.Key));
		Assert.Equal([null], groups[1]);
	}

	[Fact]
	public async Task Join_NullKeysNeverMatch()
	{
		IAsyncEnumerable<string?> inner = new string?[] { "a", null }.ToAsyncEnumerable();

		List<string> rows = await Paged<string?>("a", null)
			.Join(inner, o => o, i => i, (o, i) => $"{o}{i}")
			.ToListAsync();

		Assert.Equal(["aa"], rows);
	}

	[Fact]
	public async Task Except_EmptyFirstNeverEnumeratesOther()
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
	public async Task OrderBy_EvaluatesTheKeyOncePerElement()
	{
		int calls = 0;

		List<int> ordered = await Paged(3, 1, 2, 6, 5, 4).OrderBy(x => { calls++; return x; }).ToListAsync();

		Assert.Equal([1, 2, 3, 4, 5, 6], ordered);
		Assert.Equal(6, calls);
	}

	[Fact]
	public void WithPagination_NameItsReceiverSource()
	{
		IAsyncPagedEnumerable<int> none = null!;

		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => none.WithManualPagination()).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => none.WithPageAwarePagination()).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => none.WithItemAwarePagination()).ParamName);
	}
}
