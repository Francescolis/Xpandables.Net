namespace AspNetCore.Net.Tests;

using Microsoft.AspNetCore.Http;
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
