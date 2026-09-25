namespace System.Tests;

public sealed class ObjectExtensionsTests
{
    [Fact]
    public void IsNull_NullObject_ReturnsTrue()
    {
        object? obj = null;

        Assert.True(obj.IsNull);
    }

    [Fact]
    public void IsNull_NonNullObject_ReturnsFalse()
    {
        object obj = "hello";

        Assert.False(obj.IsNull);
    }

    [Fact]
    public void As_ReferenceType_ReturnsCastedValue()
    {
        object obj = "hello";

        var result = obj.As<string>();

        Assert.Equal("hello", result);
    }

    [Fact]
    public void As_WrongType_ReturnsNull()
    {
        object obj = 42;

        var result = obj.As<string>();

        Assert.Null(result);
    }

    [Fact]
    public void As_WithDummyParameter_ReturnsCastedValue()
    {
        object obj = "test";

        var result = obj.As<string>(null);

        Assert.Equal("test", result);
    }

    [Fact]
    public void As_WithDummyParameter_WrongType_ReturnsNull()
    {
        object obj = 42;

        var result = obj.As<string>(null);

        Assert.Null(result);
    }

    [Fact]
    public void AsRequired_ValidType_ReturnsCastedValue()
    {
        object obj = "required";

        var result = obj.AsRequired<string>();

        Assert.Equal("required", result);
    }

    [Fact]
    public void AsRequired_NullObject_ThrowsArgumentNullException()
    {
        object? obj = null;

        Assert.Throws<ArgumentNullException>(() => obj.AsRequired<string>());
    }

    [Fact]
    public void AsRequired_WrongType_ThrowsInvalidCastException()
    {
        object obj = 42;

        Assert.Throws<InvalidCastException>(() => obj.AsRequired<string>());
    }

    [Fact]
    public void When_ConditionTrue_ExecutesAction()
    {
        var list = new List<int> { 1, 2, 3 };

		List<int> result = list.When(true, l => l.Add(4));

        Assert.Equal(4, list.Count);
        Assert.Same(list, result);
    }

    [Fact]
    public void When_ConditionFalse_SkipsAction()
    {
        var list = new List<int> { 1, 2, 3 };

		List<int> result = list.When(false, l => l.Add(4));

        Assert.Equal(3, list.Count);
        Assert.Same(list, result);
    }

    [Fact]
    public void When_ConditionTrue_AppliesFunc()
    {
        var result = "hello".When(true, s => s.ToUpper());

        Assert.Equal("HELLO", result);
    }

    [Fact]
    public void When_ConditionFalse_ReturnsOriginal()
    {
        var result = "hello".When(false, s => s.ToUpper());

        Assert.Equal("hello", result);
    }

    [Fact]
    public void When_NullAction_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => "test".When(true, (Action<string>)null!));
    }

    [Fact]
    public void When_NullFunc_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => "test".When(true, (Func<string, string>)null!));
    }
}
