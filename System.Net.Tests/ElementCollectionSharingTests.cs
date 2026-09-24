using System.Collections;
using System.Collections.ObjectModel;
using System.Results;

using Microsoft.Extensions.Primitives;

namespace System.Net.Tests;

/// <summary>
/// Pins that no <see cref="ElementCollection"/> or <see cref="ConcurrentElementCollection"/> storage
/// is shared between callers who did not ask to share it.
/// <para>
/// <see cref="ElementCollection"/> is a struct wrapping a list and a dictionary, so copying the
/// struct copies references, not entries. <c>Empty</c> used to be one process-wide instance that
/// <c>Copy()</c> returned for any empty collection and that several APIs handed out
/// (<c>ToErrors()</c>, validation and exception extensions, the JSON converter for <c>null</c>).
/// The first caller to add to what it received wrote into that global: every later "empty"
/// collection — headers and errors of unrelated requests — then carried the entry, and concurrent
/// adds corrupted the dictionary.
/// </para>
/// </summary>
public sealed class ElementCollectionSharingTests
{
	[Fact]
	public void Operator_Plus_On_An_Empty_Collection_Should_Not_Mutate_Empty()
	{
		_ = new ElementCollection() + new ElementEntry("X-Leak", "1");
		_ = ElementCollection.Empty + new ElementEntry("X-Leak", "2");

		Assert.True(ElementCollection.Empty.IsEmpty);
		Assert.True(new ElementCollection().Copy().IsEmpty);
	}

	[Fact]
	public void Empty_Should_Be_A_Fresh_Collection_For_Each_Caller()
	{
		ElementCollection first = ElementCollection.Empty;
		first.Add("X-First", "1");

		Assert.True(ElementCollection.Empty.IsEmpty);
		Assert.False(ElementCollection.Empty.ContainsKey("X-First"));
	}

	[Fact]
	public void Collection_Returned_Empty_By_An_Api_Should_Not_Leak_Into_Other_Callers()
	{
		ElementCollection errors = "not a problem-details payload".ToErrors();
		errors.Add("leaked", "value");

		Assert.True("another plain message".ToErrors().IsEmpty);
		Assert.True(ElementCollection.Empty.IsEmpty);
	}

	[Fact]
	public void Copy_Of_An_Empty_Collection_Should_Be_Independent()
	{
		var source = new ElementCollection();
		ElementCollection copy = source.Copy();

		copy.Add("X-Copy", "1");

		Assert.True(source.IsEmpty);
	}

	[Fact]
	public void Concurrent_Use_Of_Empty_Should_Never_Corrupt_Or_Leak()
	{
		Parallel.For(0, 10_000, i =>
		{
			ElementCollection collection = ElementCollection.Empty;
			collection.Add("X-Worker", i.ToString(Globalization.CultureInfo.InvariantCulture));
			_ = ElementCollection.Empty + new ElementEntry("X-Plus", "1");
		});

		Assert.True(ElementCollection.Empty.IsEmpty);
	}

	[Fact]
	public void Collections_With_Different_Counts_Should_Not_Be_Equal()
	{
		var one = ElementCollection.With("a", "1");
		var two = ElementCollection.With([new ElementEntry("a", "1"), new ElementEntry("b", "2")]);

		Assert.False(one.Equals(two));
		Assert.False(two.Equals(one));
		Assert.NotEqual(one, two);
	}

	[Fact]
	public void Equal_Collections_Should_Have_Equal_Hash_Codes_Regardless_Of_Order_And_Key_Casing()
	{
		var left = ElementCollection.With([new ElementEntry("Content-Type", "json"), new ElementEntry("X-Id", "1")]);
		var right = ElementCollection.With([new ElementEntry("x-id", "1"), new ElementEntry("content-type", "json")]);

		Assert.True(left.Equals(right));
		Assert.Equal(left.GetHashCode(), right.GetHashCode());
	}

	[Fact]
	public void Dictionary_Conversions_Should_Keep_Case_Insensitive_Lookups()
	{
		ElementCollection headers = ElementCollection.With("ReturnToken", "abc");

		Dictionary<string, StringValues> dictionary = headers.ToDictionary();
		ReadOnlyDictionary<string, StringValues> readOnly = headers.ToReadOnlyDictionary();

		Assert.True(dictionary.ContainsKey("returntoken"));
		Assert.True(readOnly.ContainsKey("RETURNTOKEN"));
	}

	[Fact]
	public void Mutating_A_Default_Collection_Should_Fail_With_A_Clear_Error()
	{
		ElementCollection uninitialised = default;

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => uninitialised.Add("k", "v"));
		Assert.Contains("default", exception.Message, StringComparison.OrdinalIgnoreCase);
		Assert.True(uninitialised.IsEmpty);
	}

	[Fact]
	public void ToResult_Should_Not_Share_Collections_With_The_Source()
	{
		Result source = Result.Success().WithHeader("X-Source", "1");
		Result<int> converted = source.ToResult<int>(5);

		converted.WithHeader("X-Converted", "2");
		converted.WithError("field", "message");
		converted.WithExtension("trace", "t");

		Assert.False(source.Headers.ContainsKey("X-Converted"));
		Assert.True(source.Errors.IsEmpty);
		Assert.True(source.Extensions.IsEmpty);
		Assert.True(converted.Headers.ContainsKey("X-Source"));
	}

	[Fact]
	public void Concurrent_Empty_Should_Be_A_Fresh_Collection_For_Each_Caller()
	{
		ConcurrentElementCollection first = ConcurrentElementCollection.Empty;
		first.Add("X-First", "1");

		Assert.True(ConcurrentElementCollection.Empty.IsEmpty);
	}

	[Fact]
	public void Concurrent_Collection_Should_Match_ElementCollection_Semantics()
	{
		var collection = new ConcurrentElementCollection();
		collection.Add("ReturnToken", "abc");
		collection.Add("returntoken", "abc");
		collection.Add("RETURNTOKEN", "def");

		ElementEntry entry = Assert.Single(collection);
		Assert.Equal("abc,def", entry.Values.ToString());
		Assert.True(collection.ContainsKey("returnToken"));
	}

	[Fact]
	public void Concurrent_Collections_Should_Compare_By_Content_Not_Enumeration_Order()
	{
		var left = new ConcurrentElementCollection();
		var right = new ConcurrentElementCollection();
		for (int i = 0; i < 64; i++)
		{
			left.Add($"k{i}", "v");
			right.Add($"K{63 - i}", "v");
		}

		Assert.True(left.Equals(right));
		Assert.Equal(left.GetHashCode(), right.GetHashCode());

		right.Add("k0", "other");
		Assert.False(left.Equals(right));
	}
}
