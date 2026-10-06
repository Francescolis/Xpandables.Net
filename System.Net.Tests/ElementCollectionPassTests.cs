using System.Collections;
using System.Net;
using System.Results;

using Microsoft.Extensions.Primitives;

namespace System.Net.Tests;

/// <summary>
/// An element collection costs its entries and what holds them, reads under one lock or none, compares and merges
/// without building anything; past eight entries it keeps an index of its keys.
/// </summary>
public sealed class ElementCollectionPassTests
{
	private static long LeastCost(Action run)
	{
		long least = long.MaxValue;
		for (int round = 0; round < 5; round++)
		{
			long before = GC.GetAllocatedBytesForCurrentThread();
			run();
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
		}

		return least;
	}

	private static ElementCollection Five()
	{
		ElementCollection collection = [];
		foreach (string key in (string[])["x-a", "x-b", "x-c", "x-d", "x-e"])
		{
			collection.Add(key, "value");
		}

		return collection;
	}

	[Fact]
	public void FiveEntries_CostTheirEntriesAndTheirList()
	{
		Assert.InRange(LeastCost(() => _ = Five()), 1, 440);
	}

	[Fact]
	public void Equals_AllocatesNothing()
	{
		ElementCollection left = Five();
		ElementCollection right = Five();
		_ = left.Equals(right);

		Assert.Equal(0, LeastCost(() => _ = left.Equals(right)));
		Assert.True(left.Equals(right));
	}

	[Fact]
	public void Enumeration_AllocatesNothing_OnceRead()
	{
		ElementCollection collection = Five();
		int seen = 0;
		foreach (ElementEntry _ in collection)
		{
			seen++;
		}

		Assert.Equal(0, LeastCost(() =>
		{
			foreach (ElementEntry entry in collection)
			{
				seen += entry.Values.Count;
			}
		}));
		Assert.Equal(5 + (5 * 5), seen);
	}

	[Theory]
	[InlineData(3)]
	[InlineData(8)]
	[InlineData(9)]
	[InlineData(40)]
	public void Lookups_IgnoreCase_BelowAndPastTheIndex(int count)
	{
		ElementCollection collection = [];
		for (int index = 0; index < count; index++)
		{
			collection.Add($"Key-{index}", $"v{index}");
		}

		collection.Add("KEY-0", "again");

		Assert.Equal(count, collection.Count);
		Assert.Equal("v0,again", collection["key-0"]!.Values.ToString());
		Assert.True(collection.ContainsKey($"KEY-{count - 1}"));
		Assert.True(collection.Remove("key-1"));
		Assert.False(collection.ContainsKey("Key-1"));
		Assert.Equal($"v{count - 1}", collection[$"key-{count - 1}"]!.Values.ToString());
		Assert.Equal(count - 1, collection.Count);
	}

	[Fact]
	public void AddingEqualValuesToAKey_KeepsThemOnce()
	{
		ElementCollection collection = [];
		collection.Add("k", "a", "b");
		collection.Add("K", "a", "b");
		collection.Add("k", "c");

		Assert.Equal("a,b,c", collection["k"]!.Values.ToString());
		Assert.Equal("k=a,b,c", collection.ToString());
	}

	[Fact]
	public void Merge_OfTwoFailures_IsTheMergedResultAndItsCollections()
	{
		Result left = Result.Failure(HttpStatusCode.Conflict).WithError("name", "taken").WithError("email", "invalid");
		Result right = Result.Failure(HttpStatusCode.Conflict).WithError("name", "taken").WithError("email", "invalid");

		Assert.InRange(LeastCost(() => _ = left.Merge(right)), 1, 400);
	}

	[Theory]
	[InlineData(MergeStrategy.Concat, "a,b", "k,z")]
	[InlineData(MergeStrategy.KeepExisting, "a", "k,z")]
	[InlineData(MergeStrategy.Replace, "b", "z,k")]
	public void Merge_Strategies(MergeStrategy strategy, string values, string order)
	{
		Result left = Result.Failure().WithError("k", "a").WithError("z", "1");
		Result right = Result.Failure().WithError("K", "b");

		Result merged = left.Merge(right, strategy);

		Assert.Equal(values, merged.Errors["k"]!.Values.ToString());
		Assert.Equal(order, string.Join(',', merged.Errors.Select(static entry => entry.Key.ToLowerInvariant())));
	}

	[Fact]
	public void Merge_Replace_PastTheIndex_MovesTheEntryLast()
	{
		Result left = Result.Failure();
		for (int index = 0; index < 12; index++)
		{
			left.WithError($"k{index}", $"v{index}");
		}

		Result merged = left.Merge(Result.Failure().WithError("K3", "new"), MergeStrategy.Replace);

		Assert.Equal(12, merged.Errors.Count);
		Assert.Equal("new", merged.Errors["k3"]!.Values.ToString());
		Assert.Equal("K3", merged.Errors.Last().Key);
		Assert.Equal("v4", merged.Errors["K4"]!.Values.ToString());
		Assert.Equal("v11", merged.Errors["k11"]!.Values.ToString());
	}

	[Fact]
	public void Merge_UndefinedStrategy_Concatenates()
	{
		Result merged = Result.Failure().WithError("k", "a").Merge(Result.Failure().WithError("k", "b"), (MergeStrategy)42);

		Assert.Equal("a,b", merged.Errors["k"]!.Values.ToString());
	}

	[Fact]
	public void DefaultEnumerator_EnumeratesNothing()
	{
		ElementCollection.Enumerator enumerator = default;

		Assert.False(enumerator.MoveNext());
	}

	[Fact]
	public void Merge_Throw_OnADuplicateKey()
	{
		Result left = Result.Failure().WithError("k", "a");
		Result right = Result.Failure().WithError("K", "b");

		Assert.Throws<InvalidOperationException>(() => left.Merge(right, MergeStrategy.Throw));
	}

	[Fact]
	public void FromAnEnumerable_IsPresized_AndMergesItsKeys()
	{
		ElementCollection collection = ElementCollection.With([new ElementEntry("a", "1"), new ElementEntry("A", "2"), new ElementEntry("b", new StringValues(["3", "4"]))]);

		Assert.Equal(2, collection.Count);
		Assert.Equal("1,2", collection["a"]!.Values.ToString());
	}
}
