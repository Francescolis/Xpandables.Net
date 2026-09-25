namespace System.Tests;

public sealed class WeakCacheEntryTests
{
    [Fact]
    public void TryGetValue_WithAliveTarget_ReturnsTrue()
    {
        var obj = new object();
        var entry = new WeakCacheEntry<object>(obj);

        var result = entry.TryGetValue(out var value);

        Assert.True(result);
        Assert.Same(obj, value);
    }

    [Fact]
    public void GetHashCode_AliveTarget_ReturnsTargetHashCode()
    {
        var obj = new object();
        var entry = new WeakCacheEntry<object>(obj);

        Assert.Equal(obj.GetHashCode(), entry.GetHashCode());
    }

    [Fact]
    public void IsExpired_ZeroMaxAge_ReturnsFalse()
    {
        var obj = new object();
        var entry = new WeakCacheEntry<object>(obj);

        Assert.False(entry.IsExpired(TimeSpan.Zero));
    }

    [Fact]
    public void IsExpired_NegativeMaxAge_ReturnsFalse()
    {
        var obj = new object();
        var entry = new WeakCacheEntry<object>(obj);

        Assert.False(entry.IsExpired(TimeSpan.FromDays(-1)));
    }

    [Fact]
    public void IsExpired_PositiveMaxAge_ImmediateAccess_ReturnsFalse()
    {
        var obj = new object();
        var entry = new WeakCacheEntry<object>(obj);

        Assert.False(entry.IsExpired(TimeSpan.FromHours(1)));
    }

    [Fact]
    public void Equals_CollectedEntry_IsStillEqualToItself()
    {
        WeakCacheEntry<object> entry = CreateAndDrop();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(entry.TryGetValue(out _));

        // Equality must stay reflexive after collection. When it was not, ConcurrentDictionary's
        // compare-and-swap retry loop could never converge on a dead entry and spun indefinitely.
        Assert.True(entry.Equals(entry));
        Assert.Equal(entry, entry);
    }

    [Runtime.CompilerServices.MethodImpl(Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakCacheEntry<object> CreateAndDrop() => new(new object());

    [Fact]
    public void CreatedAt_ReturnsCreationTime()
    {
		DateTime before = DateTime.UtcNow.AddSeconds(-1);
        var obj = new object();
        var entry = new WeakCacheEntry<object>(obj);

        Assert.True(entry.CreatedAt >= before);
        Assert.True(entry.CreatedAt <= DateTime.UtcNow.AddSeconds(1));
    }

    [Fact]
    public void Equals_SameTarget_ReturnsTrue()
    {
        var obj = new object();
        var entry1 = new WeakCacheEntry<object>(obj);
        var entry2 = new WeakCacheEntry<object>(obj);

        Assert.True(entry1.Equals(entry2));
    }

    [Fact]
    public void Equals_DifferentTargets_ReturnsFalse()
    {
        var entry1 = new WeakCacheEntry<object>(new object());
        var entry2 = new WeakCacheEntry<object>(new object());

        Assert.False(entry1.Equals(entry2));
    }

    [Fact]
    public void Equals_WithTargetObject_ReturnsTrue()
    {
        var obj = new object();
        var entry = new WeakCacheEntry<object>(obj);

        Assert.True(entry.Equals(obj));
    }

    [Fact]
    public void Equals_WithNullTargetObject_ReturnsFalse()
    {
        var entry = new WeakCacheEntry<object>(new object());

        Assert.False(entry.Equals((object?)null));
    }

    [Fact]
    public void Equals_DifferentTypeObject_ReturnsFalse()
    {
        var entry = new WeakCacheEntry<object>(new object());

        Assert.False(entry.Equals("string"));
    }

    [Fact]
    public void GetHashCode_ReturnsTargetHashCode()
    {
        var obj = new object();
        var entry = new WeakCacheEntry<object>(obj);

        Assert.Equal(obj.GetHashCode(), entry.GetHashCode());
    }

    [Fact]
    public void GetHashCode_DifferentEntries_MayDiffer()
    {
        var entry1 = new WeakCacheEntry<object>(new object());
        var entry2 = new WeakCacheEntry<object>(new object());

        Assert.NotEqual(entry1.GetHashCode(), entry2.GetHashCode());
    }

    [Fact]
    public void OperatorEquals_SameTarget_ReturnsTrue()
    {
        var obj = new object();
        var entry1 = new WeakCacheEntry<object>(obj);
        var entry2 = new WeakCacheEntry<object>(obj);

        Assert.True(entry1 == entry2);
    }

    [Fact]
    public void OperatorNotEquals_DifferentTargets_ReturnsTrue()
    {
        var entry1 = new WeakCacheEntry<object>(new object());
        var entry2 = new WeakCacheEntry<object>(new object());

        Assert.True(entry1 != entry2);
    }

    [Fact]
    public void Equals_GenericT_WithSameTarget_ReturnsTrue()
    {
        var obj = "hello";
        var entry = new WeakCacheEntry<string>(obj);

        Assert.True(entry.Equals((string?)obj));
    }

    [Fact]
    public void Equals_GenericT_WithNull_ReturnsFalse()
    {
        var entry = new WeakCacheEntry<string>("hello");

        Assert.False(entry.Equals((string?)null));
    }

}
