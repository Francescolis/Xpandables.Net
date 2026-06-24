using System.Collections;
using System.Globalization;
using System.Net;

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
    public void ChangeTypeNullable_StringToInt_ReturnsInt()
    {
        object value = "42";

        var result = value.ChangeTypeNullable(typeof(int));

        Assert.Equal(42, result);
    }

    [Fact]
    public void ChangeTypeNullable_NullInput_ReturnsNull()
    {
        object? value = null;

        var result = value.ChangeTypeNullable(typeof(int));

        Assert.Null(result);
    }

    [Fact]
    public void ChangeTypeNullable_DBNull_ReturnsNull()
    {
        object value = DBNull.Value;

        var result = value.ChangeTypeNullable(typeof(string));

        Assert.Null(result);
    }

    [Fact]
    public void ChangeTypeNullable_ExactType_ReturnsSame()
    {
        object value = "test";

        var result = value.ChangeTypeNullable(typeof(string));

        Assert.Same(value, result);
    }

    [Fact]
    public void ChangeTypeNullable_NullableInt_ReturnsInt()
    {
        object value = "123";

        var result = value.ChangeTypeNullable(typeof(int?));

        Assert.Equal(123, result);
    }

    [Fact]
    public void ChangeTypeNullable_NullConversionType_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((object)"x").ChangeTypeNullable(null!));
    }

    [Fact]
    public void ChangeTypeNullable_Generic_StringToInt_ReturnsInt()
    {
        object value = "42";

        var result = value.ChangeTypeNullable<int>();

        Assert.Equal(42, result);
    }

    [Fact]
    public void ChangeTypeNullable_Generic_NullInput_ReturnsDefault()
    {
        object? value = null;

        var result = value.ChangeTypeNullable<int>();

        Assert.Equal(0, result);
    }

    [Fact]
    public void ChangeTypeNullable_StringToGuid_ReturnsGuid()
    {
        var guid = Guid.NewGuid();
        object value = guid.ToString();

        var result = value.ChangeTypeNullable<Guid>();

        Assert.Equal(guid, result);
    }

    [Fact]
    public void ChangeTypeNullable_StringToDecimal_ReturnsDecimal()
    {
        object value = "123.45";

        var result = value.ChangeTypeNullable<decimal>(CultureInfo.InvariantCulture);

        Assert.Equal(123.45m, result);
    }

    [Fact]
    public void ChangeTypeNullable_StringToDateTime_ReturnsDateTime()
    {
        object value = "2025-01-15";

        var result = value.ChangeTypeNullable<DateTime>(CultureInfo.InvariantCulture);

        Assert.Equal(new DateTime(2025, 1, 15), result);
    }

    [Fact]
    public void ChangeTypeNullable_StringToUri_ReturnsUri()
    {
        object value = "http://example.com";

        var result = value.ChangeTypeNullable<Uri>();

        Assert.Equal(new Uri("http://example.com"), result);
    }

    [Fact]
    public void ChangeTypeNullable_StringToTimeSpan_ReturnsTimeSpan()
    {
        object value = "01:30:00";

        var result = value.ChangeTypeNullable<TimeSpan>(CultureInfo.InvariantCulture);

        Assert.Equal(new TimeSpan(1, 30, 0), result);
    }

    [Fact]
    public void ChangeTypeNullable_IntToDouble_Converts()
    {
        object value = 42;

        var result = value.ChangeTypeNullable<double>();

        Assert.Equal(42.0, result);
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

        var result = list.When(true, l => l.Add(4));

        Assert.Equal(4, list.Count);
        Assert.Same(list, result);
    }

    [Fact]
    public void When_ConditionFalse_SkipsAction()
    {
        var list = new List<int> { 1, 2, 3 };

        var result = list.When(false, l => l.Add(4));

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

    [Fact]
    public void ChangeTypeNullable_StringToEnum_ReturnsEnum()
    {
        object value = "InternalServerError";

        var result = value.ChangeTypeNullable<HttpStatusCode>();

        Assert.Equal(HttpStatusCode.InternalServerError, result);
    }

    [Fact]
    public void ChangeTypeNullable_StringToVersion_ReturnsVersion()
    {
        object value = "10.0.10";

        var result = value.ChangeTypeNullable<Version>(CultureInfo.InvariantCulture);

        Assert.Equal(new Version(10, 0, 10), result);
    }
}
