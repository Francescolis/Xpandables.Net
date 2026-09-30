using System.Rests;

namespace System.Rests.Tests;

public sealed class RestAttributeProviderTests
{
    [Fact]
    public void GetRestAttribute_WithDecoratedRequest_ReturnsAttribute()
    {
        var provider = new RestAttributeProvider();
        var serviceProvider = new TestServiceProvider();
        var request = new DecoratedRequest();

        RestAttribute attribute = provider.GetRestAttribute(request, serviceProvider);

        Assert.NotNull(attribute);
        Assert.Equal("/api/test", attribute.Path);
        Assert.Equal(RestSettings.Method.POST, attribute.Method);
    }

    [Fact]
    public void GetRestAttribute_WithBuilderRequest_ReturnsBuiltAttribute()
    {
        var provider = new RestAttributeProvider();
        var serviceProvider = new TestServiceProvider();
        var request = new BuilderRequest();

        RestAttribute attribute = provider.GetRestAttribute(request, serviceProvider);

        Assert.NotNull(attribute);
        Assert.Equal("/built/path", attribute.Path);
        Assert.Equal(RestSettings.Method.GET, attribute.Method);
    }

    [Fact]
    public void GetRestAttribute_WithBuilderRequest_UsesServiceProvider()
    {
        var serviceProvider = new TestServiceProvider();
        var provider = new RestAttributeProvider();
        var request = new BuilderRequest();

        provider.GetRestAttribute(request, serviceProvider);

        Assert.True(serviceProvider.WasCalled);
    }

    [Fact]
    public void GetRestAttribute_WithNonDecoratedNonBuilderRequest_Throws()
    {
        var provider = new RestAttributeProvider();
        var serviceProvider = new TestServiceProvider();
        var request = new UndecoratedRequest();

		RestConfigurationException exception = Assert.Throws<RestConfigurationException>(
            () => provider.GetRestAttribute(request, serviceProvider));

        Assert.Contains(nameof(RestAttribute), exception.Message);
        Assert.Contains(nameof(IRestAttributeBuilder), exception.Message);
    }

    [Fact]
    public void GetRestAttribute_NullRequest_Throws()
    {
        var provider = new RestAttributeProvider();

        Assert.Throws<ArgumentNullException>(
            () => provider.GetRestAttribute(null!, new TestServiceProvider()));
    }

    [Fact]
    public void GetRestAttribute_WithInheritedAttribute_ReturnsAttribute()
    {
        var provider = new RestAttributeProvider();
        var serviceProvider = new TestServiceProvider();
        var request = new InheritedDecoratedRequest();

        RestAttribute attribute = provider.GetRestAttribute(request, serviceProvider);

        Assert.NotNull(attribute);
        Assert.Equal("/api/test", attribute.Path);
    }

    [Fact]
    public void GetRestAttribute_WithGetDecoratedRequest_ReturnsGetAttribute()
    {
        var provider = new RestAttributeProvider();
        var serviceProvider = new TestServiceProvider();
        var request = new GetDecoratedRequest();

        RestAttribute attribute = provider.GetRestAttribute(request, serviceProvider);

        Assert.NotNull(attribute);
        Assert.Equal(RestSettings.Method.GET, attribute.Method);
        Assert.Equal("/api/get", attribute.Path);
    }

    [Fact]
    public void GetRestAttribute_WithPostDecoratedRequest_ReturnsPostAttribute()
    {
        var provider = new RestAttributeProvider();
        var serviceProvider = new TestServiceProvider();
        var request = new PostDecoratedRequest();

        RestAttribute attribute = provider.GetRestAttribute(request, serviceProvider);

        Assert.NotNull(attribute);
        Assert.Equal(RestSettings.Method.POST, attribute.Method);
        Assert.True(attribute.IsSecured);
    }
}

internal sealed class TestServiceProvider : IServiceProvider
{
    public bool WasCalled { get; private set; }

    public object? GetService(Type serviceType)
    {
        WasCalled = true;
        return null;
    }
}

[RestPost("/api/test")]
internal partial class DecoratedRequest : IRestRequest { }

internal sealed class InheritedDecoratedRequest : DecoratedRequest { }

[RestGet("/api/get")]
internal sealed partial class GetDecoratedRequest : IRestRequest { }

[RestPost("/api/post")]
internal sealed partial class PostDecoratedRequest : IRestRequest { }

internal sealed class BuilderRequest : IRestAttributeBuilder
{
    public RestAttribute Build(IServiceProvider serviceProvider)
    {
        _ = serviceProvider.GetService(typeof(object));
        return new RestGetAttribute("/built/path");
    }
}

internal sealed class UndecoratedRequest : IRestRequest { }
