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
/// The library exposes only the overloads that mirror <see cref="AsyncEnumerable"/> (no hidden convenience
/// overloads, no strategy aliases); the calls those removed overloads served bind to the aligned ones and keep
/// their behaviour.
/// </summary>
public sealed class ExtraOverloadTests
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
	public void Extra_WithPagination_NameItsReceiverSource()
	{
		IAsyncPagedEnumerable<int> none = null!;

		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => none.WithManualPagination()).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => none.WithPageAwarePagination()).ParamName);
		Assert.Equal("source", Assert.Throws<ArgumentNullException>(() => none.WithItemAwarePagination()).ParamName);
	}
}
