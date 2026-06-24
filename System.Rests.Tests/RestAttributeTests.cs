using System.Rests;

namespace System.Rests.Tests;

public sealed class RestAttributeTests
{
    [Fact]
    public void RestPostAttribute_ShouldHaveCorrectMethod()
    {
        var attribute = new RestPostAttribute("/test");
        Assert.Equal(RestSettings.Method.POST, attribute.Method);
        Assert.Equal("/test", attribute.Path);
        Assert.True(attribute.IsSecured);
        Assert.Equal("Bearer", attribute.Scheme);
    }

    [Fact]
    public void RestGetAttribute_ShouldHaveCorrectMethod()
    {
        var attribute = new RestGetAttribute("/items");
        Assert.Equal(RestSettings.Method.GET, attribute.Method);
        Assert.Equal("/items", attribute.Path);
        Assert.Equal(RestSettings.Location.Query, attribute.Location);
        Assert.False(attribute.IsSecured);
    }

    [Fact]
    public void RestPutAttribute_ShouldHaveCorrectMethod()
    {
        var attribute = new RestPutAttribute("/update");
        Assert.Equal(RestSettings.Method.PUT, attribute.Method);
        Assert.Equal("/update", attribute.Path);
        Assert.True(attribute.IsSecured);
    }

    [Fact]
    public void RestDeleteAttribute_ShouldHaveCorrectMethod()
    {
        var attribute = new RestDeleteAttribute("/remove");
        Assert.Equal(RestSettings.Method.DELETE, attribute.Method);
        Assert.Equal("/remove", attribute.Path);
        Assert.True(attribute.IsSecured);
    }

    [Fact]
    public void RestPatchAttribute_ShouldHaveCorrectMethod()
    {
        var attribute = new RestPatchAttribute("/modify");
        Assert.Equal(RestSettings.Method.PATCH, attribute.Method);
        Assert.Equal("/modify", attribute.Path);
        Assert.True(attribute.IsSecured);
    }

    [Fact]
    public void RestHeadAttribute_ShouldHaveCorrectMethod()
    {
        var attribute = new RestHeadAttribute("/headers");
        Assert.Equal(RestSettings.Method.HEAD, attribute.Method);
        Assert.Equal("/headers", attribute.Path);
        Assert.False(attribute.IsSecured);
    }

    [Fact]
    public void RestOptionsAttribute_ShouldHaveCorrectMethod()
    {
        var attribute = new RestOptionsAttribute("/options");
        Assert.Equal(RestSettings.Method.OPTIONS, attribute.Method);
        Assert.Equal("/options", attribute.Path);
        Assert.False(attribute.IsSecured);
    }

    [Fact]
    public void RestTraceAttribute_ShouldHaveCorrectMethod()
    {
        var attribute = new RestTraceAttribute("/trace");
        Assert.Equal(RestSettings.Method.TRACE, attribute.Method);
        Assert.Equal("/trace", attribute.Path);
        Assert.False(attribute.IsSecured);
    }

    [Fact]
    public void RestConnectAttribute_ShouldHaveCorrectMethod()
    {
        var attribute = new RestConnectAttribute("/connect");
        Assert.Equal(RestSettings.Method.CONNECT, attribute.Method);
        Assert.Equal("/connect", attribute.Path);
        Assert.False(attribute.IsSecured);
    }

    [Fact]
    public void RestAttribute_Defaults_ShouldBeCorrect()
    {
        var attribute = new RestAttribute();
        Assert.Equal("/", attribute.Path);
        Assert.Equal(RestSettings.Location.Body, attribute.Location);
        Assert.Equal(RestSettings.Method.POST, attribute.Method);
        Assert.Equal(RestSettings.DataFormat.Json, attribute.DataFormat);
        Assert.Equal(RestSettings.BodyFormat.String, attribute.BodyFormat);
        Assert.Equal(RestSettings.ContentType.Json, attribute.ContentType);
        Assert.Equal(RestSettings.ContentType.Json, attribute.Accept);
        Assert.False(attribute.IsSecured);
        Assert.Equal("Bearer", attribute.Scheme);
    }

    [Fact]
    public void RestAttribute_Properties_ShouldBeSettable()
    {
        var attribute = new RestAttribute
        {
            Path = "/custom",
            Location = RestSettings.Location.Query | RestSettings.Location.Header,
            DataFormat = RestSettings.DataFormat.Xml,
            BodyFormat = RestSettings.BodyFormat.ByteArray,
            ContentType = RestSettings.ContentType.Xml,
            Accept = RestSettings.ContentType.Xml,
            IsSecured = true,
            Scheme = "Custom"
        };

        Assert.Equal("/custom", attribute.Path);
        Assert.Equal(RestSettings.Location.Query | RestSettings.Location.Header, attribute.Location);
        Assert.Equal(RestSettings.DataFormat.Xml, attribute.DataFormat);
        Assert.Equal(RestSettings.BodyFormat.ByteArray, attribute.BodyFormat);
        Assert.Equal(RestSettings.ContentType.Xml, attribute.ContentType);
        Assert.Equal(RestSettings.ContentType.Xml, attribute.Accept);
        Assert.True(attribute.IsSecured);
        Assert.Equal("Custom", attribute.Scheme);
    }
}
