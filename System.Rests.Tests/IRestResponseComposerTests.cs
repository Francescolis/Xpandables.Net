using System.Collections;
using System.Net;
using System.Rests;
using System.Rests.ResponseBuilders;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace System.Rests.Tests;

public sealed class IRestResponseComposerTests
{
    [Fact]
    public void RestResponseFailureComposer_CanCompose_WithFailureResponse_ReturnsTrue()
    {
        var composer = new RestResponseFailureComposer();
		RestResponseContext context = CreateFailureContext();
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public void RestResponseFailureComposer_CanCompose_WithSuccessResponse_ReturnsFalse()
    {
        var composer = new RestResponseFailureComposer();
		RestResponseContext context = CreateSuccessContext();
        Assert.False(composer.CanCompose(context));
    }

    [Fact]
    public void RestResponseFailureComposer_CanCompose_NullContext_Throws()
    {
        var composer = new RestResponseFailureComposer();
        Assert.Throws<ArgumentNullException>(() => composer.CanCompose(null!));
    }

    [Fact]
    public async Task RestResponseFailureComposer_ComposeAsync_ReturnsFailureResponse()
    {
        var composer = new RestResponseFailureComposer();
		RestResponseContext context = CreateFailureContext();
        RestResponse response = await composer.ComposeAsync(context);

        Assert.False(response.IsSuccess);
        Assert.True(response.IsFailure);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotNull(response.Exception);
    }

    [Fact]
    public async Task RestResponseFailureComposer_ComposeAsync_WithSuccessContext_Throws()
    {
        var composer = new RestResponseFailureComposer();
		RestResponseContext context = CreateSuccessContext();
        await Assert.ThrowsAsync<InvalidOperationException>(() => composer.ComposeAsync(context).AsTask());
    }

    [Fact]
    public void RestResponseNoContentComposer_CanCompose_WithNoContent_ReturnsTrue()
    {
        var composer = new RestResponseNoContentComposer();
		RestResponseContext context = CreateNoContentContext();
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public void RestResponseNoContentComposer_CanCompose_WithContent_ReturnsFalse()
    {
        var composer = new RestResponseNoContentComposer();
		RestResponseContext context = CreateContentContext();
        Assert.False(composer.CanCompose(context));
    }

    [Fact]
    public async Task RestResponseNoContentComposer_ComposeAsync_ReturnsEmptyResponse()
    {
        var composer = new RestResponseNoContentComposer();
		RestResponseContext context = CreateNoContentContext();
        RestResponse response = await composer.ComposeAsync(context);

        Assert.True(response.IsSuccess);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Null(response.Result);
    }

    [Fact]
    public void RestResponseContentComposer_CanCompose_WithSuccessAndNoResultType_ReturnsTrue()
    {
        var composer = new RestResponseContentComposer();
		RestResponseContext context = CreateContentContext();
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public void RestResponseContentComposer_CanCompose_WithFailure_ReturnsFalse()
    {
        var composer = new RestResponseContentComposer();
		RestResponseContext context = CreateFailureContext();
        Assert.False(composer.CanCompose(context));
    }

    [Fact]
    public void RestResponseContentComposer_CanCompose_WithResultType_ReturnsFalse()
    {
        var composer = new RestResponseContentComposer();
		RestResponseContext context = CreateResultContext();
        Assert.False(composer.CanCompose(context));
    }

    [Fact]
    public async Task RestResponseContentComposer_ComposeAsync_WithTextContent_ReturnsStringResult()
    {
        var composer = new RestResponseContentComposer();
		RestResponseContext context = CreateJsonContentContext();
        RestResponse response = await composer.ComposeAsync(context);

        Assert.True(response.IsSuccess);
        Assert.Equal("{\"key\":\"value\"}", response.Result);
    }

    [Fact]
    public void RestResponseResultComposer_CanCompose_WithResultType_ReturnsTrue()
    {
        var composer = new RestResponseResultComposer(new TestJsonRespSerializerContext());
		RestResponseContext context = CreateResultContext();
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public void RestResponseResultComposer_CanCompose_WithoutResultType_ReturnsFalse()
    {
        var composer = new RestResponseResultComposer(new TestJsonRespSerializerContext());
		RestResponseContext context = CreateContentContext();
        Assert.False(composer.CanCompose(context));
    }

    [Fact]
    public async Task RestResponseResultComposer_ComposeAsync_DeserializesResult()
    {
        var composer = new RestResponseResultComposer(new TestJsonRespSerializerContext());
		RestResponseContext context = CreateTypedResultContext();
        RestResponse response = await composer.ComposeAsync(context);

        Assert.True(response.IsSuccess);
    }

    [Fact]
    public void RestResponseStreamComposer_CanCompose_WithStreamRequest_ReturnsTrue()
    {
        var composer = new RestResponseStreamComposer(new TestJsonRespSerializerContext());
		RestResponseContext context = CreateStreamContext();
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public void RestResponseStreamComposer_CanCompose_WithoutStreamRequest_ReturnsFalse()
    {
        var composer = new RestResponseStreamComposer(new TestJsonRespSerializerContext());
		RestResponseContext context = CreateContentContext();
        Assert.False(composer.CanCompose(context));
    }

    [Fact]
    public void RestResponseStreamPagedComposer_CanCompose_WithPagedRequest_ReturnsTrue()
    {
        var composer = new RestResponseStreamPagedComposer(new TestJsonRespSerializerContext());
		RestResponseContext context = CreatePagedContext();
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public void RestResponseStreamPagedComposer_CanCompose_WithoutPagedRequest_ReturnsFalse()
    {
        var composer = new RestResponseStreamPagedComposer(new TestJsonRespSerializerContext());
		RestResponseContext context = CreateContentContext();
        Assert.False(composer.CanCompose(context));
    }

    private static RestResponseContext CreateFailureContext()
    {
        var message = new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent("Not Found"),
            Version = new Version(1, 1)
        };
        return new RestResponseContext
        {
            Request = new TestSimpleRespRequest(),
            Message = message,
            IsAborted = false
        };
    }

    private static RestResponseContext CreateSuccessContext()
    {
        var message = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("ok"),
            Version = new Version(1, 1)
        };
        return new RestResponseContext
        {
            Request = new TestSimpleRespRequest(),
            Message = message,
            IsAborted = false
        };
    }

    private static RestResponseContext CreateNoContentContext()
    {
        var message = new HttpResponseMessage(HttpStatusCode.NoContent)
        {
            Version = new Version(1, 1)
        };
        return new RestResponseContext
        {
            Request = new TestSimpleRespRequest(),
            Message = message,
            IsAborted = false
        };
    }

    private static RestResponseContext CreateContentContext()
    {
        var message = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("content"),
            Version = new Version(1, 1)
        };
        return new RestResponseContext
        {
            Request = new TestSimpleRespRequest(),
            Message = message,
            IsAborted = false
        };
    }

    private static RestResponseContext CreateJsonContentContext()
    {
        var message = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"key\":\"value\"}"),
            Version = new Version(1, 1)
        };
        message.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        return new RestResponseContext
        {
            Request = new TestSimpleRespRequest(),
            Message = message,
            IsAborted = false
        };
    }

    private static RestResponseContext CreateResultContext()
    {
        var message = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("\"test result\""),
            Version = new Version(1, 1)
        };
        return new RestResponseContext
        {
            Request = new TestResultRespRequest(),
            Message = message,
            IsAborted = false
        };
    }

    private static RestResponseContext CreateTypedResultContext()
    {
        var message = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("\"hello\""),
            Version = new Version(1, 1)
        };
        return new RestResponseContext
        {
            Request = new TestTypedResultRespRequest(),
            Message = message,
            IsAborted = false
        };
    }

    private static RestResponseContext CreateStreamContext()
    {
        var message = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("[]"),
            Version = new Version(1, 1)
        };
        return new RestResponseContext
        {
            Request = new TestStreamResultRespRequest(),
            Message = message,
            IsAborted = false
        };
    }

    private static RestResponseContext CreatePagedContext()
    {
        var message = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("[]"),
            Version = new Version(1, 1)
        };
        return new RestResponseContext
        {
            Request = new TestPagedResultRespRequest(),
            Message = message,
            IsAborted = false
        };
    }
}

internal sealed class TestSimpleRespRequest : IRestRequest { }

internal sealed class TestResultRespRequest : IRestRequestResult
{
    public Type ResultType => typeof(string);
}

internal sealed class TestTypedResultRespRequest : IRestRequestResult<string> { }

internal sealed class TestStreamResultRespRequest : IRestRequestStream<string> { }

internal sealed class TestPagedResultRespRequest : IRestRequestStreamPaged<string>
{
    Type IRestRequestStreamPaged.ResultType => typeof(string);
}

internal sealed class TestJsonRespSerializerContext : IJsonSerializerContext
{
    public JsonSerializerOptions SerializerOptions { get; } = new(JsonSerializerOptions.Default);

    public JsonTypeInfo ResolveJsonTypeInfo(Type type) =>
        JsonSerializerOptions.Default.GetTypeInfo(type)
            ?? throw new InvalidOperationException($"No metadata for {type}");
}
