namespace System.Handlers.UnitTests;

public sealed class HandlerOptionsTests
{
    [Fact]
    public void Default_HasExceptionBehaviorAtOrder0()
    {
		HandlerOptions options = HandlerOptions.Default;
		HandlerOptions.PipelineOrder order = Assert.Single(options.BehaviorOrders, o => o.PipelineName == "ExceptionBehavior");
        Assert.Equal(0, order.Order);
    }

    [Fact]
    public void Default_HasCachingBehaviorAtOrder2()
    {
		HandlerOptions options = HandlerOptions.Default;
		HandlerOptions.PipelineOrder order = Assert.Single(options.BehaviorOrders, o => o.PipelineName == "CachingBehavior");
        Assert.Equal(2, order.Order);
    }

    [Fact]
    public void Default_HasAuthorizationBehaviorAtOrder1()
    {
		HandlerOptions options = HandlerOptions.Default;
		HandlerOptions.PipelineOrder order = Assert.Single(options.BehaviorOrders, o => o.PipelineName == "AuthorizationBehavior");
        Assert.Equal(1, order.Order);
    }

    [Fact]
    public void Default_HasEmptyPreAndPostBehaviors()
    {
		HandlerOptions options = HandlerOptions.Default;
        Assert.Empty(options.PreBehaviorOrders);
        Assert.Empty(options.PostBehaviorOrders);
    }

    [Fact]
    public void CustomOptions_OverrideDefaults()
    {
        var options = new HandlerOptions
        {
            BehaviorOrders = [new() { PipelineName = "Custom", Order = 5 }],
            PreBehaviorOrders = [new() { PipelineName = "Pre", Order = 0 }],
            PostBehaviorOrders = [new() { PipelineName = "Post", Order = 0 }]
        };

		HandlerOptions.PipelineOrder behaviorOrder = Assert.Single(options.BehaviorOrders);
        Assert.Equal("Custom", behaviorOrder.PipelineName);
        Assert.Equal(5, behaviorOrder.Order);

		HandlerOptions.PipelineOrder preOrder = Assert.Single(options.PreBehaviorOrders);
        Assert.Equal("Pre", preOrder.PipelineName);

		HandlerOptions.PipelineOrder postOrder = Assert.Single(options.PostBehaviorOrders);
        Assert.Equal("Post", postOrder.PipelineName);
    }
}
