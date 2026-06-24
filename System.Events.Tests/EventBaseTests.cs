namespace System.Events.Tests;

public sealed class EventBaseTests
{
    [Fact]
    public void OccurredOn_ShouldDefaultToUtcNow()
    {
        var before = DateTime.UtcNow;
        IEvent sut = new TestEvent();
        var after = DateTime.UtcNow;

        Assert.InRange(sut.OccurredOn, before, after.AddTicks(1));
    }

    [Fact]
    public void EventId_ShouldBeNonEmptyVersion7()
    {
        IEvent sut = new TestEvent();

        Assert.NotEqual(Guid.Empty, sut.EventId);

        byte[] bytes = sut.EventId.ToByteArray();
        Assert.Equal(0x70, bytes[7] & 0xF0);
    }

    [Fact]
    public void GetEventName_ShouldReturnTypeName()
    {
        IEvent sut = new TestEvent();
        Assert.Equal(nameof(TestEvent), sut.GetEventName());
    }

    [Fact]
    public void CausationId_ShouldBeNullByDefault()
    {
        IEvent sut = new TestEvent();
        Assert.Null(sut.CausationId);
    }

    [Fact]
    public void CorrelationId_ShouldBeNullByDefault()
    {
        IEvent sut = new TestEvent();
        Assert.Null(sut.CorrelationId);
    }

    [Fact]
    public void CausationId_And_CorrelationId_ShouldBeSettable()
    {
        var causation = "causation-123";
        var correlation = "correlation-456";

        IEvent sut = new TestEvent
        {
            CausationId = causation,
            CorrelationId = correlation
        };

        Assert.Equal(causation, sut.CausationId);
        Assert.Equal(correlation, sut.CorrelationId);
    }

    [Fact]
    public void TryGetCausationGuidId_ShouldReturnFalse_WhenCausationIdIsNull()
    {
        IEvent sut = new TestEvent();
        Assert.False(sut.TryGetCausationGuidId(out _));
    }

    [Fact]
    public void TryGetCausationGuidId_ShouldReturnFalse_WhenCausationIdIsEmpty()
    {
        IEvent sut = new TestEvent { CausationId = "" };
        Assert.False(sut.TryGetCausationGuidId(out _));
    }

    [Fact]
    public void TryGetCausationGuidId_ShouldReturnFalse_WhenCausationIdIsWhitespace()
    {
        IEvent sut = new TestEvent { CausationId = "   " };
        Assert.False(sut.TryGetCausationGuidId(out _));
    }

    [Fact]
    public void TryGetCausationGuidId_ShouldReturnFalse_WhenCausationIdIsInvalid()
    {
        IEvent sut = new TestEvent { CausationId = "not-a-guid" };
        Assert.False(sut.TryGetCausationGuidId(out _));
    }

    [Fact]
    public void TryGetCausationGuidId_ShouldReturnParsedGuid()
    {
        var guid = Guid.CreateVersion7();
        IEvent sut = new TestEvent { CausationId = guid.ToString() };

        Assert.True(sut.TryGetCausationGuidId(out var result));
        Assert.Equal(guid, result);
    }

    [Fact]
    public void TryGetCorrelationGuidId_ShouldReturnFalse_WhenCorrelationIdIsNull()
    {
        IEvent sut = new TestEvent();
        Assert.False(sut.TryGetCorrelationGuidId(out _));
    }

    [Fact]
    public void TryGetCorrelationGuidId_ShouldReturnFalse_WhenCorrelationIdIsEmpty()
    {
        IEvent sut = new TestEvent { CorrelationId = "" };
        Assert.False(sut.TryGetCorrelationGuidId(out _));
    }

    [Fact]
    public void TryGetCorrelationGuidId_ShouldReturnFalse_WhenCorrelationIdIsWhitespace()
    {
        IEvent sut = new TestEvent { CorrelationId = "   " };
        Assert.False(sut.TryGetCorrelationGuidId(out _));
    }

    [Fact]
    public void TryGetCorrelationGuidId_ShouldReturnFalse_WhenCorrelationIdIsInvalid()
    {
        IEvent sut = new TestEvent { CorrelationId = "not-a-guid" };
        Assert.False(sut.TryGetCorrelationGuidId(out _));
    }

    [Fact]
    public void TryGetCorrelationGuidId_ShouldReturnParsedGuid()
    {
        var guid = Guid.CreateVersion7();
        IEvent sut = new TestEvent { CorrelationId = guid.ToString() };

        Assert.True(sut.TryGetCorrelationGuidId(out var result));
        Assert.Equal(guid, result);
    }

    [Fact]
    public void OccurredOn_ShouldBeOverridable()
    {
        var expected = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        IEvent sut = new TestEvent { OccurredOn = expected };

        Assert.Equal(expected, sut.OccurredOn);
    }

    [Fact]
    public void EventId_ShouldBeOverridable()
    {
        var expected = Guid.Parse("00000000-0000-0000-0000-000000000001");
        IEvent sut = new TestEvent { EventId = expected };

        Assert.Equal(expected, sut.EventId);
    }

    [Fact]
    public void OccurredOn_ShouldBeNearUtcNow_WhenConstructed()
    {
        var before = DateTime.UtcNow.AddTicks(-1);
        IEvent sut = new TestEvent();
        var after = DateTime.UtcNow.AddTicks(1);

        Assert.InRange(sut.OccurredOn, before, after);
    }

    [Fact]
    public void GetEventName_ShouldReturnDerivedTypeName()
    {
        IEvent sut = new TestEvent();
        Assert.Equal(nameof(TestEvent), sut.GetEventName());
    }

    private sealed record TestEvent : EventBase;
}
