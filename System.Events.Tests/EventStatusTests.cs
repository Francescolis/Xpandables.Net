namespace System.Events.Tests;

public sealed class EventStatusTests
{
    [Fact]
    public void ShouldHave_ACTIVE_Value()
    {
        Assert.Equal(0, (int)EventStatus.ACTIVE);
        Assert.Equal("ACTIVE", EventStatus.ACTIVE.ToString());
    }

    [Fact]
    public void ShouldHave_ACCEPTED_Value()
    {
        Assert.Equal(1, (int)EventStatus.ACCEPTED);
        Assert.Equal("ACCEPTED", EventStatus.ACCEPTED.ToString());
    }

    [Fact]
    public void ShouldHave_DUPLICATE_Value()
    {
        Assert.Equal(2, (int)EventStatus.DUPLICATE);
        Assert.Equal("DUPLICATE", EventStatus.DUPLICATE.ToString());
    }

    [Fact]
    public void ShouldHave_PENDING_Value()
    {
        Assert.Equal(3, (int)EventStatus.PENDING);
        Assert.Equal("PENDING", EventStatus.PENDING.ToString());
    }

    [Fact]
    public void ShouldHave_PROCESSING_Value()
    {
        Assert.Equal(4, (int)EventStatus.PROCESSING);
        Assert.Equal("PROCESSING", EventStatus.PROCESSING.ToString());
    }

    [Fact]
    public void ShouldHave_DELETED_Value()
    {
        Assert.Equal(5, (int)EventStatus.DELETED);
        Assert.Equal("DELETED", EventStatus.DELETED.ToString());
    }

    [Fact]
    public void ShouldHave_SUSPENDED_Value()
    {
        Assert.Equal(6, (int)EventStatus.SUSPENDED);
        Assert.Equal("SUSPENDED", EventStatus.SUSPENDED.ToString());
    }

    [Fact]
    public void ShouldHave_ONERROR_Value()
    {
        Assert.Equal(7, (int)EventStatus.ONERROR);
        Assert.Equal("ONERROR", EventStatus.ONERROR.ToString());
    }

    [Fact]
    public void ShouldHave_PROCESSED_Value()
    {
        Assert.Equal(8, (int)EventStatus.PROCESSED);
        Assert.Equal("PROCESSED", EventStatus.PROCESSED.ToString());
    }

    [Fact]
    public void ShouldHaveAllNineValues()
    {
		EventStatus[] values = Enum.GetValues<EventStatus>();
        Assert.Equal(9, values.Length);
        Assert.Contains(EventStatus.ACTIVE, values);
        Assert.Contains(EventStatus.ACCEPTED, values);
        Assert.Contains(EventStatus.DUPLICATE, values);
        Assert.Contains(EventStatus.PENDING, values);
        Assert.Contains(EventStatus.PROCESSING, values);
        Assert.Contains(EventStatus.DELETED, values);
        Assert.Contains(EventStatus.SUSPENDED, values);
        Assert.Contains(EventStatus.ONERROR, values);
        Assert.Contains(EventStatus.PROCESSED, values);
    }

    [Fact]
    public void ShouldBeValidUnderlyingType()
    {
		Type underlyingType = Enum.GetUnderlyingType(typeof(EventStatus));
        Assert.Equal(typeof(int), underlyingType);
    }

    [Fact]
    public void ShouldParseFromString()
    {
        Assert.True(Enum.TryParse<EventStatus>("ACTIVE", out EventStatus active));
        Assert.Equal(EventStatus.ACTIVE, active);

        Assert.True(Enum.TryParse<EventStatus>("PROCESSED", out EventStatus processed));
        Assert.Equal(EventStatus.PROCESSED, processed);
    }

    [Fact]
    public void ShouldNotParseInvalidString()
    {
        Assert.False(Enum.TryParse<EventStatus>("INVALID", out _));
    }
}
