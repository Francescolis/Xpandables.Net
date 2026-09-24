namespace AspNetCore.Net.Tests;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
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
    public void ToResult_FromModelStateDictionary_ThrowsArgumentNullException_WhenModelStateIsNull()
    {
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
            ((ModelStateDictionary)null!).ToResult());
        Assert.Equal("modelState", exception.ParamName);
    }

    [Fact]
    public void ToResult_FromModelStateDictionary_ReturnsFailure_WhenModelStateHasErrors()
    {
        var modelState = new ModelStateDictionary();
        modelState.AddModelError("name", "Name is required");
        modelState.AddModelError("email", "Email is invalid");

        var result = modelState.ToResult();

        Assert.False(result.IsSuccess);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Equal(2, result.Errors.Count);
    }

    [Fact]
    public void ToResult_FromModelStateDictionary_ReturnsEmptyResult_WhenModelStateIsValid()
    {
        var modelState = new ModelStateDictionary();

        var result = modelState.ToResult();

        Assert.False(result.IsSuccess);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void ToResult_FromModelStateDictionary_UsesCustomStatusCode()
    {
        var modelState = new ModelStateDictionary();
        modelState.AddModelError("name", "Name is required");

        var result = modelState.ToResult(HttpStatusCode.UnprocessableEntity);

        Assert.Equal((HttpStatusCode)422, result.StatusCode);
    }

    [Fact]
    public void ToResult_FromModelStateDictionary_IncludesErrorMessages()
    {
        var modelState = new ModelStateDictionary();
        modelState.AddModelError("field1", "Error 1");
        modelState.AddModelError("field1", "Error 2");

        var result = modelState.ToResult();

		ElementEntry entry = Assert.Single(result.Errors);
        Assert.Equal("field1", entry.Key);
        Assert.Equal(2, entry.Values.Count);
        Assert.Equal("Error 1", entry.Values[0]);
        Assert.Equal("Error 2", entry.Values[1]);
    }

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
    public void ToModelStateDictionary_ThrowsArgumentNullException_WhenResultIsNull()
    {
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
            ((Result)null!).ToModelStateDictionary());
        Assert.Equal("result", exception.ParamName);
    }

    [Fact]
    public void ToModelStateDictionary_ReturnsEmpty_WhenResultHasNoErrors()
    {
        var result = Result.Success();

        var modelState = result.ToModelStateDictionary();

        Assert.Empty(modelState);
        Assert.True(modelState.IsValid);
    }

    [Fact]
    public void ToModelStateDictionary_ReturnsErrors_WhenResultHasErrors()
    {
		Result result = Result.Failure()
            .WithError("name", "Name is required")
            .WithError("email", "Email is invalid");

        var modelState = result.ToModelStateDictionary();

        Assert.False(modelState.IsValid);
        Assert.Equal(2, modelState.ErrorCount);
        Assert.NotNull(modelState["name"]);
        Assert.NotNull(modelState["email"]);
    }

    [Fact]
    public void ToModelStateDictionary_IncludesException_WhenIsDevelopment()
    {
		Result result = Result.Failure()
            .WithException(new InvalidOperationException("dev error"))
            .WithError("field", "error");

        var modelState = result.ToModelStateDictionary(isDevelopment: true);

        Assert.NotNull(modelState["exception"]);
    }

    [Fact]
    public void ToModelStateDictionary_DoesNotIncludeException_WhenNotDevelopment()
    {
		Result result = Result.Failure()
            .WithException(new InvalidOperationException("prod error"))
            .WithError("field", "error");

        var modelState = result.ToModelStateDictionary(isDevelopment: false);

        Assert.False(modelState.ContainsKey("exception"));
    }

    [Fact]
    public void ToActionResult_ThrowsArgumentNullException_WhenResultIsNull()
    {
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
            ((Result)null!).ToActionResult());
        Assert.Equal("result", exception.ParamName);
    }

    [Fact]
    public void ToActionResult_ReturnsObjectResult_WithCorrectStatusCode()
    {
        var result = Result.Success(HttpStatusCode.OK);

		IActionResult actionResult = result.ToActionResult();

		ObjectResult objectResult = Assert.IsType<ObjectResult>(actionResult);
        Assert.Equal(200, objectResult.StatusCode);
        Assert.Same(result, objectResult.Value);
    }

    [Fact]
    public void ToActionResult_SetsFailureStatusCode()
    {
        var result = Result.Failure(HttpStatusCode.NotFound);

		IActionResult actionResult = result.ToActionResult();

		ObjectResult objectResult = Assert.IsType<ObjectResult>(actionResult);
        Assert.Equal(404, objectResult.StatusCode);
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
