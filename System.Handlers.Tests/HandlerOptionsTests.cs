namespace System.Handlers.Tests;

public sealed class HandlerOptionsTests
{
    [Fact]
    public void Default_HasExceptionBehaviorAtOrder0()
    {
        HandlerOptions options = HandlerOptions.Default;
        HandlerOptions.PipelineOrder order = Assert.Single(
            options.BehaviorOrders, o => o.PipelineName == "ExceptionBehavior");
        Assert.Equal(0, order.Order);
    }

    [Fact]
    public void Default_HasCachingBehaviorAtOrder1()
    {
        HandlerOptions options = HandlerOptions.Default;
        HandlerOptions.PipelineOrder order = Assert.Single(
            options.BehaviorOrders, o => o.PipelineName == "CachingBehavior");
        Assert.Equal(1, order.Order);
    }

    [Fact]
    public void Default_HasAuthorizationBehaviorAtOrder2()
    {
        HandlerOptions options = HandlerOptions.Default;
        HandlerOptions.PipelineOrder order = Assert.Single(
            options.BehaviorOrders, o => o.PipelineName == "AuthorizationBehavior");
        Assert.Equal(2, order.Order);
    }

    [Fact]
    public void Default_HasEmptyPreAndPostBehaviors()
    {
        HandlerOptions options = HandlerOptions.Default;
        Assert.Empty(options.PreBehaviorOrders);
        Assert.Empty(options.PostBehaviorOrders);
    }

    [Fact]
    public void Default_BehaviorOrdersAreReadOnly()
    {
        HandlerOptions options = HandlerOptions.Default;
        Assert.IsAssignableFrom<IReadOnlyCollection<HandlerOptions.PipelineOrder>>(options.BehaviorOrders);
    }

    [Fact]
    public void Default_OverriddenOrder_ReplacesDefault()
    {
        var options = new HandlerOptions
        {
            BehaviorOrders =
            [
                new() { PipelineName = "MyCustomBehavior", Order = 99 },
            ],
            PreBehaviorOrders = [],
            PostBehaviorOrders = []
        };

        Assert.Single(options.BehaviorOrders);
        Assert.Equal("MyCustomBehavior", options.BehaviorOrders.First().PipelineName);
        Assert.Equal(99, options.BehaviorOrders.First().Order);
    }

    [Fact]
    public void CustomOptions_OverrideDefaults()
    {
        var options = new HandlerOptions
        {
            BehaviorOrders = [new HandlerOptions.PipelineOrder { PipelineName = "Custom", Order = 5 }],
            PreBehaviorOrders = [new HandlerOptions.PipelineOrder { PipelineName = "Pre", Order = 0 }],
            PostBehaviorOrders = [new HandlerOptions.PipelineOrder { PipelineName = "Post", Order = 0 }]
        };

        HandlerOptions.PipelineOrder behaviorOrder = Assert.Single(options.BehaviorOrders);
        Assert.Equal("Custom", behaviorOrder.PipelineName);
        Assert.Equal(5, behaviorOrder.Order);

        HandlerOptions.PipelineOrder preOrder = Assert.Single(options.PreBehaviorOrders);
        Assert.Equal("Pre", preOrder.PipelineName);

        HandlerOptions.PipelineOrder postOrder = Assert.Single(options.PostBehaviorOrders);
        Assert.Equal("Post", postOrder.PipelineName);
    }

    [Fact]
    public void PipelineOrder_PropertiesAreSettable()
    {
        var order = new HandlerOptions.PipelineOrder
        {
            PipelineName = "TestPipeline",
            Order = 42
        };

        Assert.Equal("TestPipeline", order.PipelineName);
        Assert.Equal(42, order.Order);
    }

    [Fact]
    public void PipelineOrder_UsesRecordEquality()
    {
        var a = new HandlerOptions.PipelineOrder { PipelineName = "A", Order = 1 };
        var b = new HandlerOptions.PipelineOrder { PipelineName = "A", Order = 1 };
        var c = new HandlerOptions.PipelineOrder { PipelineName = "A", Order = 2 };

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }
}
