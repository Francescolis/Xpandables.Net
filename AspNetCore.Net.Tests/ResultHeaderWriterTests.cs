namespace AspNetCore.Net.Tests;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Results;

public sealed class ResultHeaderWriterTests
{
    [Fact]
    public async Task WriteAsync_ThrowsArgumentNullException_WhenContextIsNull()
    {
        var sut = new ResultHeaderWriter();
        var result = Result.Success();

		ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            sut.WriteAsync(null!, result));
        Assert.Equal("context", exception.ParamName);
    }

    [Fact]
    public async Task WriteAsync_ThrowsArgumentNullException_WhenResultIsNull()
    {
        var sut = new ResultHeaderWriter();
        var context = new DefaultHttpContext();

		ArgumentNullException exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            sut.WriteAsync(context, null!));
        Assert.Equal("result", exception.ParamName);
    }

    [Fact]
    public async Task WriteAsync_SetsStatusCode_FromResult()
    {
        var sut = new ResultHeaderWriter();
        var context = new DefaultHttpContext();
        var result = Result.Failure(HttpStatusCode.NotFound);

        await sut.WriteAsync(context, result);

        Assert.Equal(404, context.Response.StatusCode);
    }

    [Fact]
    public async Task WriteAsync_BodilessSuccess_SetsNoContentType()
    {
        // A response without a body has no content type; the JSON default was applied to every response.
        var sut = new ResultHeaderWriter();
        var context = new DefaultHttpContext();
        var result = Result.Success();

        await sut.WriteAsync(context, result);

        Assert.Null(context.Response.ContentType);
    }

    [Fact]
    public async Task WriteAsync_DoesNotOverrideContentType_WhenAlreadySet()
    {
        var sut = new ResultHeaderWriter();
        var context = new DefaultHttpContext();
        context.Response.ContentType = "text/plain";
        var result = Result.Success();

        await sut.WriteAsync(context, result);

        Assert.Equal("text/plain", context.Response.ContentType);
    }

    [Fact]
    public async Task WriteAsync_SetsLocationHeader_WhenResultHasLocation()
    {
        var sut = new ResultHeaderWriter();
        var context = new DefaultHttpContext();
        var location = new Uri("https://example.com/resource");
		Result result = Result.Success().WithLocation(location);

        await sut.WriteAsync(context, result);

        Assert.Equal("https://example.com/resource", context.Response.Headers.Location);
    }

    [Theory] // A2: Kestrel throws on a non-ASCII or control character, turning a handled result into a 500
    [InlineData("café", false)]
    [InlineData("a\u0001b", false)]
    [InlineData("a\tb", true)]
    [InlineData("plain value", true)]
    public async Task WriteAsync_HeaderValue_IsWrittenOnlyWhenVisibleAscii(string value, bool written)
    {
        var context = new DefaultHttpContext();

        await new ResultHeaderWriter().WriteAsync(context, Result.Success().WithHeader("X-Name", value));

        Assert.Equal(written, context.Response.Headers.ContainsKey("X-Name"));
    }

    [Theory] // final review: Kestrel requires a token as header name; "(" or "/" made it throw
    [InlineData("X(Bad)", false)]
    [InlineData("X/Bad", false)]
    [InlineData("X-Good_1.v2~", true)]
    public async Task WriteAsync_HeaderName_IsWrittenOnlyWhenAToken(string name, bool written)
    {
        var context = new DefaultHttpContext();

        await new ResultHeaderWriter().WriteAsync(context, Result.Success().WithHeader(name, "value"));

        Assert.Equal(written, context.Response.Headers.ContainsKey(name));
    }

    [Theory] // A2: Uri.ToString() is unescaped (the kind is explicit: on Unix "/x" with RelativeOrAbsolute is a file URI)
    [InlineData("https://exämple.com/commandes/é?q=ü", UriKind.Absolute, "https://xn--exmple-cua.com/commandes/%C3%A9?q=%C3%BC")]
    [InlineData("/commandes/é", UriKind.Relative, "/commandes/%C3%A9")]
    [InlineData("/a b", UriKind.Relative, "/a%20b")]
    public async Task WriteAsync_NonAsciiLocation_IsEscaped(string location, UriKind kind, string expected)
    {
        var context = new DefaultHttpContext();

        await new ResultHeaderWriter().WriteAsync(context, Result.Success().WithLocation(new Uri(location, kind)));

        Assert.Equal(expected, context.Response.Headers.Location);
    }

    [Fact] // A2 review focus: an escaped relative location is not escaped again
    public async Task WriteAsync_EscapedRelativeLocation_IsWrittenAsIs()
    {
        var context = new DefaultHttpContext();

        await new ResultHeaderWriter().WriteAsync(context, Result.Success().WithLocation(new Uri("/a%20b?x=1", UriKind.Relative)));

        Assert.Equal("/a%20b?x=1", context.Response.Headers.Location);
    }

    [Fact] // A2 (owner ruling): the challenge is the authentication handler's; the library echoed the request Host as realm
    public async Task WriteAsync_Unauthorized_WritesNoChallenge()
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().AddAuthentication().AddCookie().Services.BuildServiceProvider()
        };
        context.Request.Host = new HostString("attacker.example");

        await new ResultHeaderWriter().WriteAsync(context, Result.Failure(HttpStatusCode.Unauthorized));

        Assert.Equal(0, context.Response.Headers.WWWAuthenticate.Count);
    }

    [Fact]
    public async Task WriteAsync_DoesNotSetLocation_WhenResultIsFailure()
    {
        var sut = new ResultHeaderWriter();
        var context = new DefaultHttpContext();
        var location = new Uri("https://example.com/resource");
		Result result = Result.Failure().WithLocation(location);

        await sut.WriteAsync(context, result);

        Assert.True(context.Response.Headers.Location.Count == 0);
    }

    [Fact]
    public async Task WriteAsync_AppendsCustomHeaders_FromResult()
    {
        var sut = new ResultHeaderWriter();
        var context = new DefaultHttpContext();
		Result result = Result.Success()
            .WithHeader("X-Custom", "value1");

        await sut.WriteAsync(context, result);

        Assert.Equal("value1", context.Response.Headers["X-Custom"]);
    }

    [Fact]
    public async Task WriteAsync_AppendsMultipleHeaders_FromResult()
    {
        var sut = new ResultHeaderWriter();
        var context = new DefaultHttpContext();
		Result result = Result.Success()
            .WithHeader("X-One", "1")
            .WithHeader("X-Two", "2");

        await sut.WriteAsync(context, result);

        Assert.Equal("1", context.Response.Headers["X-One"]);
        Assert.Equal("2", context.Response.Headers["X-Two"]);
    }

    [Fact]
    public async Task WriteAsync_SetsSuccessStatusCode_ForSuccessfulResult()
    {
        var sut = new ResultHeaderWriter();
        var context = new DefaultHttpContext();
        var result = Result.Success(HttpStatusCode.Created);

        await sut.WriteAsync(context, result);

        Assert.Equal(201, context.Response.StatusCode);
    }
}
