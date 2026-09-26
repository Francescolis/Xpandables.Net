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
using System.Reflection;
using static System.AsyncPaged.Tests.AlignedOperatorTestKit;

namespace System.AsyncPaged.Tests;

/// <summary>
/// Pins the BCL-aligned behaviour and signatures of Order, OrderDescending, OrderBy, OrderByDescending,
/// ThenBy, ThenByDescending and Reverse on a paged sequence (3.4, 3.7, B6–B11 of the System.AsyncPaged review).
/// </summary>
public sealed class AlignedOrderingOperatorTests
{
	[Fact]
	public async Task Aligned_OrderBy_KeySelectorRunsOncePerElement()
	{
		IAsyncPagedEnumerable<int> source = Paged(5, 3, 6, 1, 4, 2);
		int calls = 0;

		List<int> sorted = await source.OrderBy(x => { calls++; return x; }, comparer: null).ToListAsync();

		Assert.Equal([1, 2, 3, 4, 5, 6], sorted);
		Assert.Equal(6, calls);
	}

	[Fact]
	public async Task Aligned_OrderByDescending_KeySelectorRunsOncePerElement()
	{
		IAsyncPagedEnumerable<int> source = Paged(5, 3, 6, 1, 4, 2);
		int calls = 0;

		List<int> sorted = await source.OrderByDescending(x => { calls++; return x; }, comparer: null).ToListAsync();

		Assert.Equal([6, 5, 4, 3, 2, 1], sorted);
		Assert.Equal(6, calls);
	}

	[Fact]
	public async Task Aligned_ThenBy_SecondaryKeyRunsForEveryElement()
	{
		IAsyncPagedEnumerable<int> source = Paged(3, 1, 2);
		int ascending = 0;
		int descending = 0;

		_ = await source.OrderBy(x => x).ThenBy(x => { ascending++; return x; }, comparer: null).ToListAsync();
		_ = await source.OrderBy(x => x).ThenByDescending(x => { descending++; return x; }, comparer: null).ToListAsync();

		Assert.Equal(3, ascending);
		Assert.Equal(3, descending);
	}

	[Fact]
	public async Task Aligned_Order_SortsWithTheComparer()
	{
		IAsyncPagedEnumerable<string> source = Paged("b", "A", "c");

		Assert.Equal(["A", "b", "c"], await source.Order(StringComparer.OrdinalIgnoreCase).ToListAsync());
		Assert.Equal(["c", "b", "A"], await source.OrderDescending(StringComparer.OrdinalIgnoreCase).ToListAsync());
	}

	[Fact]
	public void Aligned_ThenBy_ComparerDefaultsToNull()
	{
		foreach (string name in new[] { nameof(OrderingExtensions.ThenBy), nameof(OrderingExtensions.ThenByDescending) })
		{
			MethodInfo method = typeof(OrderingExtensions).GetMethods().Single(m =>
				m.Name == name
				&& m.GetParameters().Length == 3
				&& m.GetParameters()[1].ParameterType.GetGenericTypeDefinition() == typeof(Func<,>));
			ParameterInfo comparer = method.GetParameters()[2];

			Assert.Equal("comparer", comparer.Name);
			Assert.True(comparer.HasDefaultValue);
			Assert.Null(comparer.DefaultValue);
		}
	}

	[Fact]
	public void Aligned_Order_UsesTheBclTypeParameterName()
	{
		foreach (string name in new[] { nameof(OrderingExtensions.Order), nameof(OrderingExtensions.OrderDescending) })
		{
			MethodInfo method = typeof(OrderingExtensions).GetMethods().Single(m => m.Name == name && m.GetParameters().Length == 2);

			Assert.Equal("T", method.GetGenericArguments()[0].Name);
		}
	}

	[Fact]
	public async Task Aligned_Ordering_BindsWithBclParameterNames()
	{
		IAsyncPagedEnumerable<int> source = Paged(2, 3, 1);

		IOrderedAsyncPagedEnumerable<int> ordered = source.OrderBy(keySelector: x => x % 2, comparer: null);
		IOrderedAsyncPagedEnumerable<int> thenBy = ordered.ThenBy(keySelector: x => x, comparer: null);
		IOrderedAsyncPagedEnumerable<int> order = source.Order(comparer: null);
		IOrderedAsyncPagedEnumerable<int> orderDescending = source.OrderDescending(comparer: null);
		IAsyncPagedEnumerable<int> reversed = source.Reverse();

		Assert.Equal([2, 1, 3], await thenBy.ToListAsync());
		Assert.Equal([1, 2, 3], await order.ToListAsync());
		Assert.Equal([3, 2, 1], await orderDescending.ToListAsync());
		Assert.Equal([1, 3, 2], await reversed.ToListAsync());
	}
}
