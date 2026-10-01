namespace AspNetCore.Net.Tests;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Results;
using System.Collections;

public sealed class ResultExtensionsTests
{
    [Fact]
    public void ToResult_FromBadHttpRequestException_ThrowsArgumentNullException_WhenExceptionIsNull()
    {
        var context = new DefaultHttpContext();

		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
            ((BadHttpRequestException)null!).ToResult(context));
        Assert.Equal("exception", exception.ParamName);
    }

    [Fact]
    public void ToResult_FromBadHttpRequestException_ThrowsArgumentNullException_WhenContextIsNull()
    {
        var context = new DefaultHttpContext();

		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
        {
            ((BadHttpRequestException)null!).ToResult(context);
        });
        Assert.Equal("exception", exception.ParamName);
    }

    [Fact]
    public void ToProblemDetails_ThrowsArgumentNullException_WhenResultIsNull()
    {
        var context = new DefaultHttpContext();

		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
            ((Result)null!).ToProblemDetails(context));
        Assert.Equal("result", exception.ParamName);
    }

    [Fact]
    public void ToProblemDetails_ThrowsArgumentNullException_WhenContextIsNull()
    {
        var result = Result.Failure();

		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
            result.ToProblemDetails(null!));
        Assert.Equal("context", exception.ParamName);
    }

    [Fact]
    public void ToProblemDetails_ReturnsHttpValidationProblemDetails_ForClientError()
    {
		Result result = Result.Failure(HttpStatusCode.BadRequest)
            .WithError("field", "error");
        var context = new DefaultHttpContext();
		ServiceProvider services = new ServiceCollection()
            .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment { EnvironmentName = Environments.Development })
            .BuildServiceProvider();
        context.RequestServices = services;

        var problemDetails = result.ToProblemDetails(context);

        // The framework type, not MVC's subclass: only it has source-generated metadata (trimming, native AOT).
        HttpValidationProblemDetails validation = Assert.IsType<HttpValidationProblemDetails>(problemDetails);
        Assert.Equal(400, problemDetails.Status);
        Assert.Equal(["error"], validation.Errors["field"]);
    }

    [Fact]
    public void ToProblemDetails_ReturnsProblemDetails_ForServerError()
    {
        var result = Result.Failure(HttpStatusCode.InternalServerError);
        var context = new DefaultHttpContext();
		ServiceProvider services = new ServiceCollection()
            .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment { EnvironmentName = Environments.Development })
            .BuildServiceProvider();
        context.RequestServices = services;

        var problemDetails = result.ToProblemDetails(context);

        Assert.IsType<ProblemDetails>(problemDetails);
        Assert.Equal(500, problemDetails.Status);
    }

    [Fact]
    public void ToProblemDetails_SetsInstance_FromRequest()
    {
        var result = Result.Failure(HttpStatusCode.BadRequest);
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = "/api/test";
        context.Request.QueryString = new QueryString("?id=1");
		ServiceProvider services = new ServiceCollection()
            .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment { EnvironmentName = Environments.Development })
            .BuildServiceProvider();
        context.RequestServices = services;

        var problemDetails = result.ToProblemDetails(context);

        // RFC 9457 section 3.1: 'instance' is a URI reference identifying the occurrence. It
        // previously prefixed the HTTP verb — not part of a URI — and appended the query string,
        // which routinely carries tokens that should not be echoed back in an error body.
        Assert.Equal("/api/test", problemDetails.Instance);
        Assert.DoesNotContain("POST", problemDetails.Instance, StringComparison.Ordinal);
        Assert.DoesNotContain("id=1", problemDetails.Instance, StringComparison.Ordinal);
    }

    [Fact]
    public void ToProblemDetails_SetsType_ToAUriReference()
    {
        var result = Result.Failure(HttpStatusCode.NotFound);
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/test";
		ServiceProvider services = new ServiceCollection()
            .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment { EnvironmentName = Environments.Development })
            .BuildServiceProvider();
        context.RequestServices = services;

        var problemDetails = result.ToProblemDetails(context);

        // RFC 9457 section 3.1.1: 'type' is a URI reference, not a CLR type name. The old value also
        // leaked the exception's type to clients with no development-only guard on this path.
        Assert.NotNull(problemDetails.Type);
        Assert.True(Uri.TryCreate(problemDetails.Type, UriKind.RelativeOrAbsolute, out _));
        Assert.Contains("404", problemDetails.Type, StringComparison.Ordinal);
    }

    [Fact]
    public void ToProblemDetails_SetsTitleAndDetail_FromStatusCode()
    {
        var result = Result.Failure(HttpStatusCode.NotFound);
        var context = new DefaultHttpContext();
		ServiceProvider services = new ServiceCollection()
            .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment { EnvironmentName = Environments.Production })
            .BuildServiceProvider();
        context.RequestServices = services;

        var problemDetails = result.ToProblemDetails(context);

        Assert.Equal("Not Found", problemDetails.Title);
        Assert.Equal("Please refer to the errors property for additional details", problemDetails.Detail);
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "Test";
        public string WebRootPath { get; set; } = ".";
        public IFileProvider WebRootFileProvider { get; set; } = null!;
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}
