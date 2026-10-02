using System.Collections;
using System.Collections.ObjectModel;
using System.Net.Http.Headers;
using System.Rests;

namespace System.Rests.Tests;

public sealed class RestRequestTypesTests
{
    [Fact]
    public void IRestRequest_Name_ReturnsTypeName()
    {
        IRestRequest request = new TestRequest();
        Assert.Equal(nameof(TestRequest), request.Name);
    }

    [Fact]
    public void IRestRequest_ResultType_DefaultIsNull()
    {
        IRestRequest request = new TestRequest();
        Assert.Null(request.ResultType);
    }

    [Fact]
    public void IRestRequestResult_ResultType_ReturnsExplicitType()
    {
        var request = new TestResultRequest();
        Assert.Equal(typeof(string), request.ResultType);
    }

    [Fact]
    public void IRestRequestResultOfT_ResultType_ReturnsGenericType()
    {
        IRestRequestResult request = new TestTypedResultRequest();
        Assert.Equal(typeof(int), request.ResultType);
    }

    [Fact]
    public void IRestRequestStream_ResultType_ReturnsExplicitType()
    {
        var request = new TestStreamRequest();
        Assert.Equal(typeof(byte[]), request.ResultType);
    }

    [Fact]
    public void IRestRequestStreamOfT_ResultType_ReturnsGenericType()
    {
        IRestRequestStream request = new TestTypedStreamRequest();
        Assert.Equal(typeof(string), request.ResultType);
    }

    [Fact]
    public void IRestRequestStreamPaged_ResultType_ReturnsExplicitType()
    {
        var request = new TestPagedRequest();
        Assert.Equal(typeof(string), request.ResultType);
    }

    [Fact]
    public void IRestRequestStreamPagedOfT_ResultType_ReturnsGenericType()
    {
        IRestRequestStreamPaged request = new TestTypedPagedRequest();
        Assert.Equal(typeof(int), request.ResultType);
    }

    [Fact]
    public void IRestBasicAuthentication_GetAuthenticationHeaderValue_ReturnsValue()
    {
        var request = new TestBasicAuthRequest();
        AuthenticationHeaderValue header = request.GetAuthenticationHeaderValue();
        Assert.Equal("Basic", header.Scheme);
        Assert.Equal("dGVzdDp0ZXN0", header.Parameter);
    }

    [Fact]
    public void IRestByteArray_GetByteArrayContent_ReturnsContent()
    {
        var request = new TestByteArrayRequest();
        ByteArrayContent content = request.GetByteArrayContent();
        Assert.NotNull(content);
    }

    [Fact]
    public void IRestCookie_GetCookieHeaderValue_ReturnsDictionary()
    {
        var request = new TestCookieRequest();
        IDictionary<string, object?> cookies = request.GetCookieHeaderValue();
        Assert.Equal("value1", cookies["key1"]);
    }

    [Fact]
    public void IRestFormUrlEncoded_GetFormUrlEncodedContent_ReturnsContent()
    {
        var request = new TestFormUrlEncodedRequest();
        FormUrlEncodedContent content = request.GetFormUrlEncodedContent();
        Assert.NotNull(content);
    }

    [Fact]
    public void IRestHeader_GetHeaders_ReturnsElementCollection()
    {
        var request = new TestHeaderRequest();
        IReadOnlyCollection<ElementEntry> headers = request.GetHeaders();
        Assert.Empty(headers);
    }

    [Fact]
    public void IRestHeader_GetHeaderModelName_DefaultReturnsNull()
    {
        IRestHeader request = new TestHeaderRequest();
        Assert.Null(request.GetHeaderModelName());
    }

    [Fact]
    public void IRestMultipart_GetMultipartContent_ReturnsContent()
    {
        var request = new TestMultipartRequest();
        MultipartFormDataContent content = request.GetMultipartContent();
        Assert.NotNull(content);
    }

    [Fact]
    public void IRestPathString_GetPathString_ReturnsDictionary()
    {
        var request = new TestPathStringRequest();
        IDictionary<string, string> path = request.GetPathString();
        Assert.Equal("123", path["id"]);
    }

    [Fact]
    public void IRestQueryString_GetQueryString_ReturnsDictionary()
    {
        var request = new TestQueryStringRequest();
        IDictionary<string, string?>? query = request.GetQueryString();
        Assert.Equal("value", query!["key"]);
    }

    [Fact]
    public void IRestStream_GetStreamContent_ReturnsContent()
    {
        var request = new TestStreamContentRequest();
        StreamContent content = request.GetStreamContent();
        Assert.NotNull(content);
    }

    [Fact]
    public void IRestString_GetStringContent_DefaultReturnsThis()
    {
        IRestString request = new TestStringRequest();
        object content = request.GetStringContent();
        Assert.Same(request, content);
    }

    [Fact]
    public void IRestPatch_PatchOperations_ReturnsCollection()
    {
        var request = new TestPatchRequest();
        Collection<IPatchOperation> operations = request.PatchOperations;
        Assert.Single(operations);
        PatchOperation op = Assert.IsType<PatchOperation>(operations[0]);
        Assert.Equal("add", op.Op);
    }
}

internal sealed class TestRequest : IRestRequest { }

internal sealed class TestResultRequest : IRestRequestResult
{
    public Type ResultType => typeof(string);
}

internal sealed class TestTypedResultRequest : IRestRequestResult<int> { }

internal sealed class TestStreamRequest : IRestRequestStream
{
    public Type ResultType => typeof(byte[]);
}

internal sealed partial class TestTypedStreamRequest : IRestRequestStream<string> { }

internal sealed class TestPagedRequest : IRestRequestStreamPaged
{
    public Type ResultType => typeof(string);
}

internal sealed partial class TestTypedPagedRequest : IRestRequestStreamPaged<int>
{
    Type IRestRequestStreamPaged.ResultType => typeof(int);
}

internal sealed class TestBasicAuthRequest : IRestBasicAuthentication
{
    public AuthenticationHeaderValue GetAuthenticationHeaderValue() =>
        new("Basic", "dGVzdDp0ZXN0");
}

internal sealed class TestByteArrayRequest : IRestByteArray
{
    public ByteArrayContent GetByteArrayContent() => new([1, 2, 3]);
}

internal sealed class TestCookieRequest : IRestCookie
{
    public IDictionary<string, object?> GetCookieHeaderValue() =>
        new Dictionary<string, object?> { ["key1"] = "value1" };
}

internal sealed class TestFormUrlEncodedRequest : IRestFormUrlEncoded
{
    public FormUrlEncodedContent GetFormUrlEncodedContent() =>
        new([new KeyValuePair<string, string>("key", "value")]);
}

internal sealed class TestHeaderRequest : IRestHeader
{
    public IReadOnlyCollection<ElementEntry> GetHeaders() => [];
}

internal sealed class TestMultipartRequest : IRestMultipart
{
    public MultipartFormDataContent GetMultipartContent() => new();
}

internal sealed class TestPathStringRequest : IRestPathString
{
    public IDictionary<string, string> GetPathString() =>
        new Dictionary<string, string> { ["id"] = "123" };
}

internal sealed class TestQueryStringRequest : IRestQueryString
{
    public IDictionary<string, string?>? GetQueryString() =>
        new Dictionary<string, string?> { ["key"] = "value" };
}

internal sealed class TestStreamContentRequest : IRestStream
{
    public StreamContent GetStreamContent() => new(new MemoryStream([4, 5, 6]));
}

internal sealed class TestStringRequest : IRestString { }

internal sealed class TestPatchRequest : IRestPatch
{
    public Collection<IPatchOperation> PatchOperations { get; } =
    [
        new PatchOperation("add", "/a") { Value = "value" }
    ];
}
