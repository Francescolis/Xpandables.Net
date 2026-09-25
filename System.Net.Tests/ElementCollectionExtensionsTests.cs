using System.Collections;

namespace System.Net.Tests;

public sealed class ElementCollectionExtensionsTests
{
	[Fact]
	public void ToDictionaryString_EnumeratesTheSourceOnce()
	{
		CountingEntries source = new(new ElementEntry("a", new[] { "1", "2" }), new ElementEntry("b", "3"));

		IDictionary<string, string> dictionary = source.ToDictionaryString();

		Assert.Equal(1, source.Enumerations);
		Assert.Equal("1 2", dictionary["a"]);
		Assert.Equal("3", dictionary["b"]);
	}

	[Fact]
	public void ToDictionaryObject_EnumeratesTheSourceOnce()
	{
		CountingEntries source = new(new ElementEntry("a", new[] { "1", "2" }));

		IDictionary<string, object?> dictionary = source.ToDictionaryObject();

		Assert.Equal(1, source.Enumerations);
		Assert.Equal("1 2", dictionary["a"]);
	}

	[Fact]
	public void ToDictionary_EmptySource_ReturnsEmptyDictionaries()
	{
		Assert.Empty(new CountingEntries().ToDictionaryString());
		Assert.Empty(new CountingEntries().ToDictionaryObject());
	}

	private sealed class CountingEntries(params ElementEntry[] entries) : IEnumerable<ElementEntry>
	{
		public int Enumerations { get; private set; }

		public IEnumerator<ElementEntry> GetEnumerator()
		{
			Enumerations++;
			return ((IEnumerable<ElementEntry>)entries).GetEnumerator();
		}

		IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
	}
}
