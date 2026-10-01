using System.Collections;
using System.Net;
using System.Results;
using System.Text.Json;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;

namespace AspNetCore.Mvc.Tests;

/// <summary>Xpandables.AspNetCore.Mvc: the MVC result helpers (moved from AspNetCore.Net in A1).</summary>
public sealed class MvcResultExtensionsTests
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
	public void GetMvcJsonSerializerOptions_ThrowsArgumentNullException_WhenContextIsNull()
	{
		ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
			((HttpContext)null!).GetMvcJsonSerializerOptions());
		Assert.Equal("context", exception.ParamName);
	}


	[Fact]
	public void GetMvcJsonSerializerOptions_ReturnsOptions_FromServices()
	{
		var services = new ServiceCollection();
		services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(options =>
			options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
		ServiceProvider provider = services.BuildServiceProvider();
		var context = new DefaultHttpContext { RequestServices = provider };

		JsonSerializerOptions options = context.GetMvcJsonSerializerOptions();

		Assert.Same(JsonNamingPolicy.CamelCase, options.PropertyNamingPolicy);
	}

}
