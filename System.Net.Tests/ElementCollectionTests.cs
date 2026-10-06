using System.Collections;
using System.Results;
using System.Text.Json;

using Microsoft.Extensions.Primitives;

namespace System.Net.Tests;

public sealed class ElementCollectionTests
{
	[Fact]
	public void ElementCollection_is_a_sealed_class()
	{
		Assert.True(typeof(ElementCollection).IsClass);
		Assert.True(typeof(ElementCollection).IsSealed);
	}

	// Review Focus 1: keys differing only by case, added concurrently, end up in one entry.
	[Fact]
	public void Concurrent_adds_of_keys_differing_only_by_case_merge_into_one_entry()
	{
		ElementCollection collection = [];

		Parallel.For(0, 200, i => collection.Add(i % 2 == 0 ? "X-Id" : "x-id", $"v{i}"));

		ElementEntry entry = Assert.Single(collection);
		Assert.Equal("X-Id", entry.Key, ignoreCase: true);
		Assert.Equal(200, collection.GetStringValues("X-ID").Count);
	}

	[Fact]
	public async Task Concurrent_adds_while_enumerating_keep_every_entry_and_never_throw()
	{
		ElementCollection collection = [];
		using CancellationTokenSource stop = new();
		int passes = 0;

		Task reader = Task.Run(() =>
		{
			while (!stop.IsCancellationRequested)
			{
				foreach (ElementEntry entry in collection)
				{
					Assert.False(string.IsNullOrEmpty(entry.Key));
				}

				_ = collection.Count;
				_ = collection.ContainsKey("key-0");
				_ = collection.ToString();
				_ = Interlocked.Increment(ref passes);
			}
		});

		// Deferred minor N9(c): halfway through the adds, wait for a whole reader pass, so the reads overlap the writes.
		// A reader that failed ends the wait at once; the reader always stops, and its own failure is the one reported.
		int before = Volatile.Read(ref passes);
		bool overlapped = false;
		try
		{
			Parallel.For(0, 1000, i =>
			{
				if (i == 500)
				{
					overlapped = SpinWait.SpinUntil(
						() => Volatile.Read(ref passes) > before + 1 || reader.IsCompleted,
						TimeSpan.FromSeconds(10)) && !reader.IsCompleted;
				}

				collection.Add($"key-{i}", $"value-{i}");
			});
		}
		finally
		{
			await stop.CancelAsync();
		}

		await reader;
		Assert.True(overlapped, "the reader made no whole pass while the adds ran");

		Assert.Equal(1000, collection.Count);
		for (int i = 0; i < 1000; i++)
		{
			Assert.Equal($"value-{i}", collection.GetStringEntry($"key-{i}"));
		}
	}

	[Fact] // deferred minor N9(c): Merge snapshots its source before locking, so two collections merging into each other never deadlock
	public async Task Merging_two_collections_into_each_other_concurrently_does_not_deadlock()
	{
		ElementCollection a = [];
		ElementCollection b = [];
		for (int i = 0; i < 100; i++)
		{
			a.Add($"a{i}", "x");
			b.Add($"b{i}", "y");
		}

		Task ab = Task.Run(() => { for (int i = 0; i < 200; i++) { a.Merge(b); } });
		Task ba = Task.Run(() => { for (int i = 0; i < 200; i++) { b.Merge(a); } });
		await Task.WhenAll(ab, ba).WaitAsync(TimeSpan.FromSeconds(10));

		Assert.Equal(200, a.Count);
		Assert.Equal(200, b.Count);
	}

	[Fact]
	public void Adding_while_enumerating_the_same_instance_does_not_throw()
	{
		ElementCollection collection = ElementCollection.With("a", "1");

		foreach (ElementEntry entry in collection)
		{
			collection.Add("b", "2");
		}

		Assert.Equal(2, collection.Count);
	}

	[Fact]
	public void Writes_invalidate_the_enumeration_snapshot()
	{
		ElementCollection collection = ElementCollection.With("a", "1");
		Assert.Single(collection);

		collection.Add("b", "2");
		Assert.Equal(new[] { "a", "b" }, collection.Select(entry => entry.Key));

		collection.Clear();
		Assert.Empty(collection);
	}

	[Fact]
	public void Empty_collection_expressions_create_independent_instances()
	{
		ElementCollection first = [];
		ElementCollection second = [];

		first.Add("a", "1");

		Assert.NotSame(first, second);
		Assert.True(second.IsEmpty);
	}

	[Fact]
	public void Each_result_owns_its_collections()
	{
		var first = new Result();
		var second = new Result();

		first.Headers.Add("X-Test", "1");
		first.Errors.Add("field", "error");
		first.Extensions.Add("env", "prod");

		Assert.True(second.Headers.IsEmpty);
		Assert.True(second.Errors.IsEmpty);
		Assert.True(second.Extensions.IsEmpty);
	}

	[Fact]
	public void Copy_returns_an_independent_instance()
	{
		ElementCollection original = ElementCollection.With("a", "1");
		ElementCollection copy = original.Copy();

		copy.Add("a", "2");
		copy.Add("b", "3");

		Assert.NotSame(original, copy);
		Assert.Single(original);
		Assert.Equal("1", original.GetStringEntry("a"));
		Assert.Equal("1,2", copy.GetStringEntry("a"));
	}

	[Fact]
	public void Copy_of_an_empty_collection_is_a_new_writable_instance()
	{
		ElementCollection empty = [];
		ElementCollection firstCopy = empty.Copy();
		ElementCollection secondCopy = empty.Copy();

		firstCopy.Add("a", "1");

		Assert.NotSame(firstCopy, secondCopy);
		Assert.True(empty.IsEmpty);
		Assert.True(secondCopy.IsEmpty);
	}

	[Fact]
	public void Plus_entry_returns_a_new_collection_and_leaves_the_operand_unchanged()
	{
		ElementCollection left = ElementCollection.With("a", "1");

		ElementCollection result = left + new ElementEntry("b", "2");

		Assert.NotSame(left, result);
		Assert.Equal(new[] { "a" }, left.Keys);
		Assert.Equal(new[] { "a", "b" }, result.Keys);
	}

	[Fact]
	public void Plus_on_empty_operands_never_shares_state_between_results()
	{
		ElementCollection first = [];
		ElementCollection second = [];

		ElementCollection a = first + new ElementEntry("a", "1");
		ElementCollection b = second + new ElementEntry("b", "2");

		Assert.Equal(new[] { "a" }, a.Keys);
		Assert.Equal(new[] { "b" }, b.Keys);
		Assert.True(first.IsEmpty);
		Assert.True(second.IsEmpty);
	}

	[Fact]
	public void Plus_collection_merges_into_a_new_collection_and_leaves_both_operands_unchanged()
	{
		ElementCollection left = ElementCollection.With("a", "1");
		ElementCollection right = ElementCollection.With("A", "2");
		right.Add("b", "3");

		ElementCollection result = left + right;

		Assert.Equal("1,2", result.GetStringEntry("a"));
		Assert.Equal("3", result.GetStringEntry("b"));
		Assert.Single(left);
		Assert.Equal("1", left.GetStringEntry("a"));
		Assert.Equal(2, right.Count);
		Assert.Equal("2", right.GetStringEntry("a"));
	}

	[Fact]
	public void Minus_operators_return_new_collections_and_leave_operands_unchanged()
	{
		ElementCollection source = ElementCollection.With("a", "1");
		source.Add("b", "2");
		source.Add("c", "3");

		ElementCollection withoutA = source - "A";
		ElementCollection withoutB = source - new ElementEntry("b", "ignored");
		ElementCollection withoutAandC = source - ElementCollection.With("a", "x") - ElementCollection.With("c", "y");

		Assert.Equal(new[] { "b", "c" }, withoutA.Keys);
		Assert.Equal(new[] { "a", "c" }, withoutB.Keys);
		Assert.Equal(new[] { "b" }, withoutAandC.Keys);
		Assert.Equal(new[] { "a", "b", "c" }, source.Keys);
	}

	[Fact]
	public void Remove_keeps_lookups_consistent_for_the_following_entries()
	{
		ElementCollection collection = ElementCollection.With("a", "1");
		collection.Add("b", "2");
		collection.Add("c", "3");

		Assert.True(collection.Remove("A"));
		Assert.False(collection.Remove("a"));

		Assert.Equal("2", collection.GetStringEntry("b"));
		Assert.Equal("3", collection.GetStringEntry("c"));
		Assert.Equal(new[] { "b", "c" }, collection.Keys);
	}

	[Fact]
	public void Merge_with_itself_changes_nothing()
	{
		ElementCollection collection = ElementCollection.With("a", "1");

		collection.Merge(collection);

		Assert.Single(collection);
		Assert.Equal("1", collection.GetStringEntry("a"));
	}

	[Fact]
	public void Equality_ignores_entry_order_and_key_casing_and_hash_codes_agree()
	{
		ElementCollection x = [];
		x.Add("a", "1");
		x.Add("b", "2");
		ElementCollection y = [];
		y.Add("B", "2");
		y.Add("A", "1");

		Assert.True(x.Equals(y));
		Assert.True(x.Equals((object)y));
		Assert.True(x == y);
		Assert.False(x != y);
		Assert.Equal(x.GetHashCode(), y.GetHashCode());
	}

	[Fact]
	public void Equality_compares_values_and_counts()
	{
		ElementCollection x = ElementCollection.With("a", "1");
		ElementCollection larger = ElementCollection.With("a", "1");
		larger.Add("b", "2");

		Assert.False(x.Equals(ElementCollection.With("a", "2")));
		Assert.False(x.Equals(larger));
		Assert.False(larger.Equals(x));
	}

	[Fact]
	public void Equality_with_null_is_false_and_two_nulls_are_equal()
	{
		ElementCollection x = [];
		ElementCollection? none = null;

		Assert.False(x.Equals(none));
		Assert.False(x.Equals((object?)null));
		Assert.False(x == none);
		Assert.True(x != none);
		Assert.True(none == null);
	}

	[Fact]
	public void Json_round_trip_through_ElementCollectionContext_preserves_entries()
	{
		ElementCollection original = [];
		original.Add("email", "Required", "Invalid");
		original.Add("name", "Too long");

		string json = JsonSerializer.Serialize(original, ElementCollectionContext.Default.ElementCollection);
		ElementCollection? restored = JsonSerializer.Deserialize(json, ElementCollectionContext.Default.ElementCollection);

		Assert.NotNull(restored);
		Assert.NotSame(original, restored);
		Assert.True(original.Equals(restored));
		Assert.Equal(new[] { "email", "name" }, restored.Keys);
		Assert.Equal("Required,Invalid", restored.GetStringEntry("email"));
	}

	[Fact]
	public void Json_read_skips_array_items_that_are_not_entry_objects()
	{
		const string json = """[{"key":"a","values":["1"]},[{"key":"x","values":["y"]}],7,{"key":"b","values":["2"]}]""";

		ElementCollection? restored = JsonSerializer.Deserialize(json, ElementCollectionContext.Default.ElementCollection);

		Assert.NotNull(restored);
		Assert.Equal(new[] { "a", "b" }, restored.Keys);
	}

	[Fact]
	public void Json_null_reads_as_an_empty_collection()
	{
		ElementCollection? fromNull = JsonSerializer.Deserialize("null", ElementCollectionContext.Default.ElementCollection);

		Assert.NotNull(fromNull);
		Assert.True(fromNull.IsEmpty);
		Assert.True("null".ToElementCollection().IsEmpty);
	}

	[Fact]
	public void Null_collection_arguments_throw_ArgumentNullException()
	{
		ElementCollection collection = ElementCollection.With("a", "1");
		ElementCollection nothing = null!;

		Assert.Throws<ArgumentNullException>(() => collection.Merge(nothing));
		Assert.Throws<ArgumentNullException>(() => ElementCollection.With((IEnumerable<ElementEntry>)null!));
		Assert.Throws<ArgumentNullException>(() => ElementCollection.Subtract(nothing, collection));
		Assert.Throws<ArgumentNullException>(() => ElementCollection.Subtract(collection, nothing));
		Assert.Throws<ArgumentNullException>(() => nothing + collection);
		Assert.Throws<ArgumentNullException>(() => collection + nothing);
		Assert.Throws<ArgumentNullException>(() => nothing - "a");
		Assert.Throws<ArgumentNullException>(() => new Result().WithHeaders(nothing));
	}

	[Fact]
	public void ToReadOnlyDictionary_and_ToDictionary_return_every_entry()
	{
		ElementCollection collection = ElementCollection.With("a", "1", "2");
		collection.Add("b", "3");

		IReadOnlyDictionary<string, StringValues> readOnly = collection.ToReadOnlyDictionary();
		Dictionary<string, StringValues> copy = collection.ToDictionary();

		Assert.Equal(2, readOnly.Count);
		Assert.Equal("1,2", readOnly["a"].ToString());
		Assert.Equal("3", copy["b"].ToString());
	}

	[Fact]
	public void FromDictionary_merges_keys_that_differ_only_in_case()
	{
		var source = new Dictionary<string, StringValues>(StringComparer.Ordinal)
		{
			["Status"] = "PENDING",
			["status"] = "ACTIVATED",
		};

		ElementCollection collection = ElementCollection.FromDictionary(source);

		Assert.Single(collection);
		Assert.Equal("PENDING,ACTIVATED", collection.GetStringEntry("STATUS"));
	}

	[Theory]
	[InlineData(1)]
	[InlineData(9)]
	public void Key_lookups_refuse_a_null_or_empty_key_whatever_the_size(int count)
	{
		var collection = ElementCollection.With(Enumerable.Range(0, count).Select(index => new ElementEntry($"key{index}", "value")));

		Assert.Throws<ArgumentNullException>(() => collection.TryGetEntry(null!, out _));
		Assert.Throws<ArgumentException>(() => collection.TryGetEntry(string.Empty, out _));
		Assert.Throws<ArgumentNullException>(() => collection.ContainsKey(null!));
		Assert.Throws<ArgumentException>(() => collection.ContainsKey(string.Empty));
	}
}
