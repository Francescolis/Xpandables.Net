using System.Collections;
using System.Net.Http.Headers;

namespace System.Rests.Tests;

using static RestSettings;

public sealed class RestRequestBuilderTests
{
    [Fact]
    public void Create_ReturnsRequestBuilder()
    {
        RequestBuilder builder = RestRequestBuilder.Create();
        Assert.NotNull(builder);
    }

    [Fact]
    public void Create_Generic_ReturnsResultRequestBuilder()
    {
        ResultRequestBuilder<string> builder = RestRequestBuilder.Create<string>();
        Assert.NotNull(builder);
    }

    [Fact]
    public void CreateStream_ReturnsStreamRequestBuilder()
    {
        StreamRequestBuilder<string> builder = RestRequestBuilder.CreateStream<string>();
        Assert.NotNull(builder);
    }

    [Fact]
    public void CreateStreamPaged_ReturnsStreamPagedRequestBuilder()
    {
        StreamPagedRequestBuilder<string> builder = RestRequestBuilder.CreateStreamPaged<string>();
        Assert.NotNull(builder);
    }

    [Fact]
    public void Get_SetsMethodAndPath()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.Equal(Method.GET, attribute.Method);
        Assert.Equal("/api/items", attribute.Path);
    }

    [Fact]
    public void Post_SetsMethodAndPath()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Post("/api/items")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.Equal(Method.POST, attribute.Method);
        Assert.Equal("/api/items", attribute.Path);
    }

    [Fact]
    public void Put_SetsMethodAndPath()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Put("/api/items/1")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.Equal(Method.PUT, attribute.Method);
        Assert.Equal("/api/items/1", attribute.Path);
    }

    [Fact]
    public void Delete_SetsMethodAndPath()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Delete("/api/items/1")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.Equal(Method.DELETE, attribute.Method);
        Assert.Equal("/api/items/1", attribute.Path);
    }

    [Fact]
    public void Patch_SetsMethodAndPath()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Patch("/api/items/1")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.Equal(Method.PATCH, attribute.Method);
        Assert.Equal("/api/items/1", attribute.Path);
    }

    [Fact]
    public void Head_SetsMethodAndPath()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Head("/api/items")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.Equal(Method.HEAD, attribute.Method);
        Assert.Equal("/api/items", attribute.Path);
    }

    [Fact]
    public void Options_SetsMethodAndPath()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Options("/api/items")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.Equal(Method.OPTIONS, attribute.Method);
        Assert.Equal("/api/items", attribute.Path);
    }

    [Fact]
    public void Trace_SetsMethodAndPath()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Trace("/api/items")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.Equal(Method.TRACE, attribute.Method);
        Assert.Equal("/api/items", attribute.Path);
    }

    [Fact]
    public void Connect_SetsMethodAndPath()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Connect("/api/items")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.Equal(Method.CONNECT, attribute.Method);
        Assert.Equal("/api/items", attribute.Path);
    }

    [Fact]
    public void Get_WithFactory_ResolvesPathFromServiceProvider()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get(new Func<IServiceProvider, string>(sp => "https://factory.example/resolved"))
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.Equal(Method.GET, attribute.Method);
    }

    [Fact]
    public void RequiresAuthentication_SetsAuthHeaderAndIsSecured()
    {
        var header = new AuthenticationHeaderValue("Bearer", "test-token");

        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .RequiresAuthentication(header)
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.True(attribute.IsSecured);
        Assert.Equal("Bearer", attribute.Scheme);

        var basicAuth = (IRestBasicAuthentication)request;
        Assert.Equal("test-token", basicAuth.GetAuthenticationHeaderValue().Parameter);
    }

    [Fact]
    public void RequiresAuthentication_WithSchemeAndParameter_SetsAuthHeader()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .RequiresAuthentication("Bearer", "my-token")
            .Build();

        Assert.True(GetAttribute(request).IsSecured);
        var basicAuth = (IRestBasicAuthentication)request;
        Assert.Equal("my-token", basicAuth.GetAuthenticationHeaderValue().Parameter);
    }

    [Fact]
    public void RequiresAuthorization_SetsIsSecuredWithoutHeader()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .RequiresAuthorization()
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.True(attribute.IsSecured);
    }

    [Fact]
    public void WithHeaders_SetsHeaders()
    {
        ElementCollection headers = ElementCollection.With("X-Custom", "value1");
        headers.Add("X-Another", "value2");

        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .WithHeaders(headers)
            .Build();

        var headerRequest = (IRestHeader)request;
        IReadOnlyCollection<ElementEntry> result = headerRequest.GetHeaders();
        Assert.Contains(result, e => e.Key == "X-Custom");
        Assert.Contains(result, e => e.Key == "X-Another");
    }

    [Fact]
    public void WithHeaders_WithModelName_SetsHeaderModelName()
    {
        ElementCollection headers = ElementCollection.With("key1", "val1");

        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .WithHeaders(headers, "X-Model")
            .Build();

        var headerRequest = (IRestHeader)request;
        Assert.Equal("X-Model", headerRequest.GetHeaderModelName());
    }

    [Fact]
    public void WithPathParameter_AddsToPathDictionary()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/users/{id}")
            .WithPathParameter("id", "42")
            .Build();

        var pathString = (IRestPathString)request;
        IDictionary<string, string> pathParams = pathString.GetPathString();
        Assert.Contains(pathParams, kvp => kvp.Key == "id" && kvp.Value == "42");
    }

    [Fact]
    public void WithPathParameters_AddsMultiple()
    {
        var parameters = new Dictionary<string, string>
        {
            ["id"] = "42",
            ["section"] = "profile"
        };

        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/users/{id}/{section}")
            .WithPathParameters(parameters)
            .Build();

        var pathString = (IRestPathString)request;
        IDictionary<string, string> pathParams = pathString.GetPathString();
        Assert.Equal("42", pathParams["id"]);
        Assert.Equal("profile", pathParams["section"]);
    }

    [Fact]
    public void WithQueryParameter_AddsToQueryDictionary()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .WithQueryParameter("page", "1")
            .WithQueryParameter("sort", "name")
            .Build();

        var queryString = (IRestQueryString)request;
        IDictionary<string, string?>? queryParams = queryString.GetQueryString();
        Assert.NotNull(queryParams);
        Assert.Equal("1", queryParams["page"]);
        Assert.Equal("name", queryParams["sort"]);
    }

    [Fact]
    public void WithQueryParameters_AddsMultiple()
    {
        var parameters = new Dictionary<string, string?>
        {
            ["page"] = "1",
            ["filter"] = null
        };

        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .WithQueryParameters(parameters)
            .Build();

        var queryString = (IRestQueryString)request;
        IDictionary<string, string?>? queryParams = queryString.GetQueryString();
        Assert.NotNull(queryParams);
        Assert.Equal("1", queryParams["page"]);
        Assert.Null(queryParams["filter"]);
    }

    [Fact]
    public void WithBody_SetsStringContent()
    {
        var body = new { Name = "test", Value = 42 };

        IRestRequest request = RestRequestBuilder.Create()
            .Post("/api/items")
            .WithBody(body)
            .Build();

        var stringRequest = (IRestString)request;
        object content = stringRequest.GetStringContent();
        Assert.Same(body, content);
    }

    [Fact]
    public void WithContentType_SetsContentType()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Post("/api/items")
            .WithBody(new { })
            .WithContentType("application/xml")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.Equal("application/xml", attribute.ContentType);
    }

    [Fact]
    public void WithAccept_SetsAccept()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .WithAccept("application/xml")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.Equal("application/xml", attribute.Accept);
    }

    [Fact]
    public void WithScheme_SetsScheme()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .RequiresAuthorization()
            .WithScheme("Custom")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.Equal("Custom", attribute.Scheme);
    }

    [Fact]
    public void WithCookie_AddsCookie()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .WithCookie("session", "abc123")
            .Build();

        var cookieRequest = (IRestCookie)request;
        IDictionary<string, object?> cookies = cookieRequest.GetCookieHeaderValue();
        Assert.Equal("abc123", cookies["session"]);
    }

    [Fact]
    public void Build_ThrowsWhenMethodNotSpecified()
    {
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
            RestRequestBuilder.Create().Build());
        Assert.Contains("HTTP method must be specified", exception.Message);
    }

    [Fact]
    public void Build_ThrowsWhenUrlNotSpecified()
    {
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
            RestRequestBuilder.Create().Get((string)null!).Build());
        Assert.Contains("Request URL must be specified", exception.Message);
    }

    [Fact]
    public void Build_Generic_ReturnsTypedRequest()
    {
        IRestRequestResult<string> request = RestRequestBuilder.Create<string>()
            .Get("/api/items")
            .Build();

        Assert.IsAssignableFrom<IRestRequestResult<string>>(request);
        Assert.Equal(typeof(string), request.ResultType);
    }

    [Fact]
    public void Build_Stream_ReturnsStreamRequest()
    {
        IRestRequestStream<string> request = RestRequestBuilder.CreateStream<string>()
            .Get("/api/items/stream")
            .Build();

        Assert.IsAssignableFrom<IRestRequestStream<string>>(request);
        Assert.Equal(typeof(string), request.ResultType);
    }

    [Fact]
    public void Build_StreamPaged_ReturnsStreamPagedRequest()
    {
        IRestRequestStreamPaged<string> request = RestRequestBuilder.CreateStreamPaged<string>()
            .Get("/api/items/paged")
            .Build();

        Assert.IsAssignableFrom<IRestRequestStreamPaged<string>>(request);
        Assert.Equal(typeof(string), request.ResultType);
    }

    [Fact]
    public void Location_ForGet_DefaultsToQuery()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.Equal(Location.Query, attribute.Location);
    }

    [Fact]
    public void Location_ForPost_WithBody_IncludesBody()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Post("/api/items")
            .WithBody(new { name = "test" })
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.True(attribute.Location.HasFlag(Location.Body));
    }

    [Fact]
    public void Location_ForPost_WithoutBody_DefaultsToQuery()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Post("/api/items")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.Equal(Location.Query, attribute.Location);
    }

    [Fact]
    public void Location_IncludesPath_WhenPathParamsSet()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/users/{id}")
            .WithPathParameter("id", "42")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.True(attribute.Location.HasFlag(Location.Path));
    }

    [Fact]
    public void Location_IncludesQuery_WhenQueryParamsSet()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .WithQueryParameter("page", "1")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.True(attribute.Location.HasFlag(Location.Query));
    }

    [Fact]
    public void Location_IncludesHeader_WhenHeadersSet()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .WithHeaders(ElementCollection.With("X-Custom", "val"))
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.True(attribute.Location.HasFlag(Location.Header));
    }

    [Fact]
    public void Location_IncludesBasicAuth_WhenAuthSet()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .RequiresAuthentication(new AuthenticationHeaderValue("Bearer", "token"))
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.True(attribute.Location.HasFlag(Location.BasicAuth));
    }

    [Fact]
    public void Location_IncludesCookie_WhenCookieSet()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .WithCookie("session", "val")
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.True(attribute.Location.HasFlag(Location.Cookie));
    }

    [Fact]
    public void FluentChain_AllMethods_PreservesType()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .RequiresAuthentication(new AuthenticationHeaderValue("Bearer", "token"))
            .WithHeaders(ElementCollection.With("X-Trace", "abc"))
            .WithPathParameter("id", "42")
            .WithQueryParameter("page", "1")
            .WithCookie("session", "xyz")
            .WithContentType("application/json")
            .WithAccept("application/json")
            .WithScheme("Bearer")
            .Build();

        Assert.NotNull(request);
        RestAttribute attribute = GetAttribute(request);
        Assert.Equal(Method.GET, attribute.Method);
    }

    [Fact]
    public void FactoryMethods_ResolvePath()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get(new Func<IServiceProvider, string>(sp => "https://factory.example/resolved"))
            .Build();

        RestAttribute attribute = GetAttribute(request);
        Assert.Equal("https://factory.example/resolved", attribute.Path);
    }

    [Fact]
    public void Request_ImplementsIRestAttributeBuilder()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .Build();

        Assert.IsAssignableFrom<IRestAttributeBuilder>(request);
    }

    [Fact]
    public void Request_ImplementsIRestPathString()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items/{id}")
            .WithPathParameter("id", "1")
            .Build();

        Assert.IsAssignableFrom<IRestPathString>(request);
    }

    [Fact]
    public void Request_ImplementsIRestQueryString()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .WithQueryParameter("page", "1")
            .Build();

        Assert.IsAssignableFrom<IRestQueryString>(request);
    }

    [Fact]
    public void Request_ImplementsIRestHeader()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .WithHeaders(ElementCollection.With("X-Custom", "val"))
            .Build();

        Assert.IsAssignableFrom<IRestHeader>(request);
    }

    [Fact]
    public void Request_ImplementsIRestString_WhenBodySet()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Post("/api/items")
            .WithBody(new { Name = "test" })
            .Build();

        Assert.IsAssignableFrom<IRestString>(request);
    }

    [Fact]
    public void Request_ImplementsIRestBasicAuthentication_WhenAuthSet()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .RequiresAuthentication(new AuthenticationHeaderValue("Bearer", "t"))
            .Build();

        Assert.IsAssignableFrom<IRestBasicAuthentication>(request);
    }

    [Fact]
    public void Request_ImplementsIRestCookie_WhenCookieSet()
    {
        IRestRequest request = RestRequestBuilder.Create()
            .Get("/api/items")
            .WithCookie("s", "v")
            .Build();

        Assert.IsAssignableFrom<IRestCookie>(request);
    }

    [Fact]
    public void Build_ThrowsOnGenericBuilder_WhenMethodNotSpecified()
    {
        Assert.Throws<InvalidOperationException>(() =>
            RestRequestBuilder.Create<string>().Build());
    }

    [Fact]
    public void Build_ThrowsOnStreamBuilder_WhenMethodNotSpecified()
    {
        Assert.Throws<InvalidOperationException>(() =>
            RestRequestBuilder.CreateStream<string>().Build());
    }

    [Fact]
    public void Build_ThrowsOnStreamPagedBuilder_WhenMethodNotSpecified()
    {
        Assert.Throws<InvalidOperationException>(() =>
            RestRequestBuilder.CreateStreamPaged<string>().Build());
    }

    private static RestAttribute GetAttribute(IRestRequest request, IServiceProvider? serviceProvider = null)
    {
        serviceProvider ??= NullServiceProvider.Instance;
        return ((IRestAttributeBuilder)request).Build(serviceProvider);
    }

    private sealed class NullServiceProvider : IServiceProvider
    {
        public static readonly NullServiceProvider Instance = new();
        public object? GetService(Type serviceType) => null;
    }
}
