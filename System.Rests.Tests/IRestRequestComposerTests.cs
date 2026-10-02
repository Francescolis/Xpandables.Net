using System.Collections;
using System.Collections.ObjectModel;
using System.Net.Http.Headers;
using System.Rests;
using System.Rests.RequestBuilders;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace System.Rests.Tests;

public sealed class IRestRequestComposerTests
{
    [Fact]
    public void RestPathStringComposer_Order_ShouldBe10()
    {
        var composer = new RestPathStringComposer();
        Assert.Equal(10, composer.Order);
    }

    [Fact]
    public void RestPathStringComposer_CanCompose_ShouldMatchCondition()
    {
        var composer = new RestPathStringComposer();
		RestRequestContext context = CreateContext(new TestPathRequest(), RestSettings.Location.Path);
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public void RestPathStringComposer_CanCompose_WithWrongLocation_ReturnsFalse()
    {
        var composer = new RestPathStringComposer();
		RestRequestContext context = CreateContext(new TestPathRequest(), RestSettings.Location.Body);
        Assert.False(composer.CanCompose(context));
    }

    [Fact]
    public void RestPathStringComposer_CanCompose_NullContext_Throws()
    {
        var composer = new RestPathStringComposer();
        Assert.Throws<ArgumentNullException>(() => composer.CanCompose(null!));
    }

    [Fact]
    public async Task RestPathStringComposer_ComposeAsync_ReplacesPathParameters()
    {
        var composer = new RestPathStringComposer();
        var attribute = new RestGetAttribute("/users/{id}/posts/{postId}")
        {
            Location = RestSettings.Location.Body | RestSettings.Location.Path
        };
        var message = new HttpRequestMessage();
        var request = new TestMultiPathRequest();
        var context = new RestRequestContext
        {
            Attribute = attribute,
            Request = request,
            Message = message,
            IsAborted = false
        };

        await composer.ComposeAsync(context);

        Assert.Equal("/users/42/posts/99", context.Message.RequestUri!.OriginalString);
    }

    [Fact]
    public void RestPathStringComposer_ComposeAsync_NullContext_Throws()
    {
        var composer = new RestPathStringComposer();
        Assert.Throws<ArgumentNullException>(() => composer.ComposeAsync(null!));
    }

    [Fact]
    public void RestQueryStringComposer_Order_ShouldBe20()
    {
        var composer = new RestQueryStringComposer();
        Assert.Equal(20, composer.Order);
    }

    [Fact]
    public void RestQueryStringComposer_CanCompose_ShouldMatchCondition()
    {
        var composer = new RestQueryStringComposer();
		RestRequestContext context = CreateContext(new TestQueryRequest(), RestSettings.Location.Query);
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public async Task RestQueryStringComposer_ComposeAsync_AddsQueryString()
    {
        var composer = new RestQueryStringComposer();
        var attribute = new RestGetAttribute("/search");
        var message = new HttpRequestMessage();
        var request = new TestQueryRequest();
        var context = new RestRequestContext
        {
            Attribute = attribute,
            Request = request,
            Message = message,
            IsAborted = false
        };

        await composer.ComposeAsync(context);

        Assert.Contains("?q=test", context.Message.RequestUri!.OriginalString);
        Assert.Contains("page=1", context.Message.RequestUri!.OriginalString);
    }

    [Fact]
    public void RestHeaderComposer_Order_ShouldBe110()
    {
        var composer = new RestHeaderComposer();
        Assert.Equal(110, composer.Order);
    }

    [Fact]
    public void RestHeaderComposer_CanCompose_ShouldMatchCondition()
    {
        var composer = new RestHeaderComposer();
		RestRequestContext context = CreateContext(new TestHeaderRequestType(), RestSettings.Location.Header);
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public async Task RestHeaderComposer_ComposeAsync_AddsHeaders()
    {
        var composer = new RestHeaderComposer();
        var attribute = new RestGetAttribute("/test") { Location = RestSettings.Location.Header };
        var message = new HttpRequestMessage();
        var request = new TestHeaderRequestType();
        var context = new RestRequestContext
        {
            Attribute = attribute,
            Request = request,
            Message = message,
            IsAborted = false
        };

        await composer.ComposeAsync(context);

        Assert.True(context.Message.Headers.Contains("X-Custom"));
    }

    [Fact]
    public void RestCookieComposer_Order_ShouldBe40()
    {
        var composer = new RestCookieComposer();
        Assert.Equal(40, composer.Order);
    }

    [Fact]
    public void RestCookieComposer_CanCompose_ShouldMatchCondition()
    {
        var composer = new RestCookieComposer();
		RestRequestContext context = CreateContext(new TestCookieRequestType(), RestSettings.Location.Cookie);
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public async Task RestCookieComposer_ComposeAsync_AddsCookies()
    {
        var composer = new RestCookieComposer();
        var attribute = new RestGetAttribute("/test") { Location = RestSettings.Location.Cookie };
        var message = new HttpRequestMessage();
        var request = new TestCookieRequestType();
        var context = new RestRequestContext
        {
            Attribute = attribute,
            Request = request,
            Message = message,
            IsAborted = false
        };

        await composer.ComposeAsync(context);
    }

    [Fact]
    public void RestBasicAuthComposer_Order_ShouldBe50()
    {
        var composer = new RestBasicAuthComposer();
        Assert.Equal(50, composer.Order);
    }

    [Fact]
    public void RestBasicAuthComposer_CanCompose_ShouldMatchCondition()
    {
        var composer = new RestBasicAuthComposer();
		RestRequestContext context = CreateContext(new TestBasicAuthRequestType(), RestSettings.Location.BasicAuth);
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public async Task RestBasicAuthComposer_ComposeAsync_SetsAuthorizationHeader()
    {
        var composer = new RestBasicAuthComposer();
        var attribute = new RestGetAttribute("/test") { Location = RestSettings.Location.BasicAuth };
        var message = new HttpRequestMessage();
        var request = new TestBasicAuthRequestType();
        var context = new RestRequestContext
        {
            Attribute = attribute,
            Request = request,
            Message = message,
            IsAborted = false
        };

        await composer.ComposeAsync(context);

        Assert.NotNull(context.Message.Headers.Authorization);
        Assert.Equal("Basic", context.Message.Headers.Authorization!.Scheme);
    }

    [Fact]
    public void RestStringComposer_Order_ShouldBe100()
    {
        var composer = new RestStringComposer(new TestJsonSerializerContext());
        Assert.Equal(100, composer.Order);
    }

    [Fact]
    public void RestStringComposer_CanCompose_ShouldMatchCondition()
    {
        var composer = new RestStringComposer(new TestJsonSerializerContext());
		RestRequestContext context = CreateStringBodyContext(new TestStringRequestType());
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public void RestByteArrayComposer_Order_ShouldBe100()
    {
        var composer = new RestByteArrayComposer();
        Assert.Equal(100, composer.Order);
    }

    [Fact]
    public void RestByteArrayComposer_CanCompose_ShouldMatchCondition()
    {
        var composer = new RestByteArrayComposer();
		RestRequestContext context = CreateByteArrayBodyContext();
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public async Task RestByteArrayComposer_ComposeAsync_SetsByteArrayContent()
    {
        var composer = new RestByteArrayComposer();
        var attribute = new RestPostAttribute("/test") { BodyFormat = RestSettings.BodyFormat.ByteArray };
        var message = new HttpRequestMessage();
        var request = new TestByteArrayRequestType();
        var context = new RestRequestContext
        {
            Attribute = attribute,
            Request = request,
            Message = message,
            IsAborted = false
        };

        await composer.ComposeAsync(context);

        Assert.NotNull(context.Message.Content);
        Assert.IsType<ByteArrayContent>(context.Message.Content);
    }

    [Fact]
    public void RestFormUrlEncodedComposer_Order_ShouldBe100()
    {
        var composer = new RestFormUrlEncodedComposer();
        Assert.Equal(100, composer.Order);
    }

    [Fact]
    public void RestFormUrlEncodedComposer_CanCompose_ShouldMatchCondition()
    {
        var composer = new RestFormUrlEncodedComposer();
		RestRequestContext context = CreateFormUrlEncodedBodyContext();
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public async Task RestFormUrlEncodedComposer_ComposeAsync_SetsFormContent()
    {
        var composer = new RestFormUrlEncodedComposer();
        var attribute = new RestPostAttribute("/test") { BodyFormat = RestSettings.BodyFormat.FormUrlEncoded };
        var message = new HttpRequestMessage();
        var request = new TestFormUrlEncodedRequestType();
        var context = new RestRequestContext
        {
            Attribute = attribute,
            Request = request,
            Message = message,
            IsAborted = false
        };

        await composer.ComposeAsync(context);

        Assert.NotNull(context.Message.Content);
        Assert.IsType<FormUrlEncodedContent>(context.Message.Content);
    }

    [Fact]
    public void RestMultipartComposer_Order_ShouldBe100()
    {
        var composer = new RestMultipartComposer();
        Assert.Equal(100, composer.Order);
    }

    [Fact]
    public void RestMultipartComposer_CanCompose_ShouldMatchCondition()
    {
        var composer = new RestMultipartComposer();
		RestRequestContext context = CreateMultipartBodyContext();
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public async Task RestMultipartComposer_ComposeAsync_SetsMultipartContent()
    {
        var composer = new RestMultipartComposer();
        var attribute = new RestPostAttribute("/test") { BodyFormat = RestSettings.BodyFormat.Multipart };
        var message = new HttpRequestMessage();
        var request = new TestMultipartRequestType();
        var context = new RestRequestContext
        {
            Attribute = attribute,
            Request = request,
            Message = message,
            IsAborted = false
        };

        await composer.ComposeAsync(context);

        Assert.NotNull(context.Message.Content);
        Assert.IsType<MultipartFormDataContent>(context.Message.Content);
    }

    [Fact]
    public void RestStreamComposer_Order_ShouldBe100()
    {
        var composer = new RestStreamComposer();
        Assert.Equal(100, composer.Order);
    }

    [Fact]
    public void RestStreamComposer_CanCompose_ShouldMatchCondition()
    {
        var composer = new RestStreamComposer();
		RestRequestContext context = CreateStreamBodyContext();
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public async Task RestStreamComposer_ComposeAsync_SetsStreamContent()
    {
        var composer = new RestStreamComposer();
        var attribute = new RestPostAttribute("/test") { BodyFormat = RestSettings.BodyFormat.Stream };
        var message = new HttpRequestMessage();
        var request = new TestStreamRequestType();
        var context = new RestRequestContext
        {
            Attribute = attribute,
            Request = request,
            Message = message,
            IsAborted = false
        };

        await composer.ComposeAsync(context);

        Assert.NotNull(context.Message.Content);
        Assert.IsType<StreamContent>(context.Message.Content);
    }

    [Fact]
    public void RestPatchComposer_Order_ShouldBe100()
    {
        var composer = new RestPatchComposer(new TestJsonSerializerContext());
        Assert.Equal(100, composer.Order);
    }

    [Fact]
    public void RestPatchComposer_CanCompose_ShouldMatchCondition()
    {
        var composer = new RestPatchComposer(new TestJsonSerializerContext());
		RestRequestContext context = CreatePatchBodyContext();
        Assert.True(composer.CanCompose(context));
    }

    [Fact]
    public async Task RestPatchComposer_ComposeAsync_SetsPatchContent()
    {
        var composer = new RestPatchComposer(new TestJsonSerializerContext());
        var attribute = new RestPatchAttribute("/test");
        var message = new HttpRequestMessage();
        var request = new TestPatchRequestType();
        var context = new RestRequestContext
        {
            Attribute = attribute,
            Request = request,
            Message = message,
            IsAborted = false
        };

        await composer.ComposeAsync(context);

        Assert.NotNull(context.Message.Content);
        Assert.IsType<ByteArrayContent>(context.Message.Content);
    }

    [Fact]
    public async Task ComposeAsync_WithUnmatchedContext_Throws()
    {
        var composer = new RestBasicAuthComposer();
        var attribute = new RestGetAttribute("/test");
        var message = new HttpRequestMessage();
        var request = new TestStringRequestType();
        var context = new RestRequestContext
        {
            Attribute = attribute,
            Request = request,
            Message = message,
            IsAborted = false
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => composer.ComposeAsync(context).AsTask());
    }

    private static RestRequestContext CreateContext(IRestRequest request, RestSettings.Location location)
    {
        var attribute = new RestAttribute { Location = location };
        return new RestRequestContext
        {
            Attribute = attribute,
            Request = request,
            Message = new HttpRequestMessage(),
            IsAborted = false
        };
    }

    private static RestRequestContext CreateStringBodyContext(IRestString request)
    {
        var attribute = new RestPostAttribute("/test");
        return new RestRequestContext
        {
            Attribute = attribute,
            Request = request,
            Message = new HttpRequestMessage(),
            IsAborted = false
        };
    }

    private static RestRequestContext CreateByteArrayBodyContext()
    {
        var attribute = new RestPostAttribute("/test") { BodyFormat = RestSettings.BodyFormat.ByteArray };
        return new RestRequestContext
        {
            Attribute = attribute,
            Request = new TestByteArrayRequestType(),
            Message = new HttpRequestMessage(),
            IsAborted = false
        };
    }

    private static RestRequestContext CreateFormUrlEncodedBodyContext()
    {
        var attribute = new RestPostAttribute("/test") { BodyFormat = RestSettings.BodyFormat.FormUrlEncoded };
        return new RestRequestContext
        {
            Attribute = attribute,
            Request = new TestFormUrlEncodedRequestType(),
            Message = new HttpRequestMessage(),
            IsAborted = false
        };
    }

    private static RestRequestContext CreateMultipartBodyContext()
    {
        var attribute = new RestPostAttribute("/test") { BodyFormat = RestSettings.BodyFormat.Multipart };
        return new RestRequestContext
        {
            Attribute = attribute,
            Request = new TestMultipartRequestType(),
            Message = new HttpRequestMessage(),
            IsAborted = false
        };
    }

    private static RestRequestContext CreateStreamBodyContext()
    {
        var attribute = new RestPostAttribute("/test") { BodyFormat = RestSettings.BodyFormat.Stream };
        return new RestRequestContext
        {
            Attribute = attribute,
            Request = new TestStreamRequestType(),
            Message = new HttpRequestMessage(),
            IsAborted = false
        };
    }

    private static RestRequestContext CreatePatchBodyContext()
    {
        var attribute = new RestPatchAttribute("/test");
        return new RestRequestContext
        {
            Attribute = attribute,
            Request = new TestPatchRequestType(),
            Message = new HttpRequestMessage(),
            IsAborted = false
        };
    }
}

internal sealed class TestPathRequest : IRestPathString
{
    public IDictionary<string, string> GetPathString() =>
        new Dictionary<string, string> { ["id"] = "42" };
}

internal sealed class TestMultiPathRequest : IRestPathString
{
    public IDictionary<string, string> GetPathString() =>
        new Dictionary<string, string> { ["id"] = "42", ["postId"] = "99" };
}

internal sealed class TestQueryRequest : IRestQueryString
{
    public IDictionary<string, string?>? GetQueryString() =>
        new Dictionary<string, string?> { ["q"] = "test", ["page"] = "1" };
}

internal sealed class TestHeaderRequestType : IRestHeader
{
    public IReadOnlyCollection<ElementEntry> GetHeaders()
    {
        var collection = new ElementCollection();
        collection.Add("X-Custom", ["value1"]);
        return collection;
    }
}

internal sealed class TestCookieRequestType : IRestCookie
{
    public IDictionary<string, object?> GetCookieHeaderValue() =>
        new Dictionary<string, object?> { ["session"] = "abc123" };
}

internal sealed class TestBasicAuthRequestType : IRestBasicAuthentication
{
    public AuthenticationHeaderValue GetAuthenticationHeaderValue() =>
        new("Basic", "dGVzdDp0ZXN0");
}

internal sealed class TestStringRequestType : IRestString { }

internal sealed class TestByteArrayRequestType : IRestByteArray
{
    public ByteArrayContent GetByteArrayContent() => new([10, 20, 30]);
}

internal sealed class TestFormUrlEncodedRequestType : IRestFormUrlEncoded
{
    public FormUrlEncodedContent GetFormUrlEncodedContent() =>
        new([new KeyValuePair<string, string>("key", "val")]);
}

internal sealed class TestMultipartRequestType : IRestMultipart
{
    public MultipartFormDataContent GetMultipartContent() => new();
}

internal sealed class TestStreamRequestType : IRestStream
{
    public StreamContent GetStreamContent() => new(new MemoryStream([1, 2, 3]));
}

internal sealed class TestPatchRequestType : IRestPatch
{
    public Collection<IPatchOperation> PatchOperations { get; } =
    [
        new PatchOperation("replace", "/name") { Value = "new-name" }
    ];
}

internal sealed class TestJsonSerializerContext : IJsonSerializerContext
{
    public JsonSerializerOptions SerializerOptions { get; }

    public TestJsonSerializerContext()
    {
        var options = new JsonSerializerOptions();
        options.TypeInfoResolverChain.Add(PatchOperationJsonContext.Default);
        SerializerOptions = options;
    }

    public JsonTypeInfo ResolveJsonTypeInfo(Type type) =>
        JsonSerializerOptions.Default.GetTypeInfo(type)
            ?? throw new InvalidOperationException($"No metadata for {type}");
}
