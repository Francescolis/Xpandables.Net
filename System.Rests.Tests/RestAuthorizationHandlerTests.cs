using System.Net;
using System.Rests;

namespace System.Rests.Tests;

public sealed class RestAuthorizationHandlerTests
{
    [Fact]
    public async Task SendAsync_WithSecuredRequest_CallsApplySecurity()
    {
        var handler = new TestAuthorizationHandler();
        var message = new HttpRequestMessage(HttpMethod.Get, "http://test.com");
        message.Options.Set(new HttpRequestOptionsKey<bool>("IsSecured"), true);

        try
        {
            using HttpResponseMessage response = await handler.SendAsyncPublic(message, CancellationToken.None);
        }
        catch (Exception)
        {
        }

        Assert.True(handler.SecurityApplied);
    }

    [Fact]
    public async Task SendAsync_WithoutSecuredRequest_DoesNotCallApplySecurity()
    {
        var handler = new TestAuthorizationHandler();
        var message = new HttpRequestMessage(HttpMethod.Get, "http://test.com");

        try
        {
            using HttpResponseMessage response = await handler.SendAsyncPublic(message, CancellationToken.None);
        }
        catch (Exception)
        {
        }

        Assert.False(handler.SecurityApplied);
    }

    [Fact]
    public async Task SendAsync_WithSecuredFalse_DoesNotCallApplySecurity()
    {
        var handler = new TestAuthorizationHandler();
        var message = new HttpRequestMessage(HttpMethod.Get, "http://test.com");
        message.Options.Set(new HttpRequestOptionsKey<bool>("IsSecured"), false);

        try
        {
            using HttpResponseMessage response = await handler.SendAsyncPublic(message, CancellationToken.None);
        }
        catch (Exception)
        {
        }

        Assert.False(handler.SecurityApplied);
    }

    [Fact]
    public async Task SendAsync_NullRequest_Throws()
    {
        var handler = new TestAuthorizationHandler();

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => handler.SendAsyncPublic(null!, CancellationToken.None));
    }

    [Fact]
    public void Handler_IsHttpClientHandler()
    {
        var handler = new TestAuthorizationHandler();
        Assert.IsAssignableFrom<HttpClientHandler>(handler);
    }

    [Fact]
    public async Task ApplySecurity_ReceivesCorrectRequest()
    {
        var handler = new TestAuthorizationHandler();
        var message = new HttpRequestMessage(HttpMethod.Post, "http://test.com/path");
        message.Options.Set(new HttpRequestOptionsKey<bool>("IsSecured"), true);

        try
        {
            using HttpResponseMessage response = await handler.SendAsyncPublic(message, CancellationToken.None);
        }
        catch (Exception)
        {
        }

        Assert.NotNull(handler.ReceivedRequest);
        Assert.Equal(HttpMethod.Post, handler.ReceivedRequest!.Method);
        Assert.Equal("http://test.com/path", handler.ReceivedRequest!.RequestUri!.ToString());
    }
}

internal sealed class TestAuthorizationHandler : RestAuthorizationHandler
{
    public bool SecurityApplied { get; private set; }
    public HttpRequestMessage? ReceivedRequest { get; private set; }

    protected override Task ApplySecurityAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        SecurityApplied = true;
        ReceivedRequest = request;
        return Task.CompletedTask;
    }

    public Task<HttpResponseMessage> SendAsyncPublic(
        HttpRequestMessage request,
        CancellationToken cancellationToken) =>
        SendAsync(request, cancellationToken);
}
