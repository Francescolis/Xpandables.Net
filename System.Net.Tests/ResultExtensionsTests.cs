using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Results;

namespace System.Net.Tests;

public sealed class ResultExtensionsTests
{
    [Fact]
    public void Try_Func_Success_ReturnsValue()
    {
        var func = () => 42;
        var result = func.Try();

        Assert.True(result.IsSuccess);
        Assert.Equal(42, result.Value);
    }

    [Fact]
    public void Try_Func_ThrowsException_ReturnsFailure()
    {
        Func<int> func = () => throw new InvalidOperationException("oops");
        var result = func.Try();

        Assert.True(result.IsFailure);
        Assert.NotNull(result.Exception);
    }

    [Fact]
    public void Try_Func_NullFunc_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((Func<int>)null!).Try());
    }

    [Fact]
    public async Task TryAsync_Task_Success_ReturnsSuccess()
    {
        var task = Task.CompletedTask;
        var result = await task.TryAsync();

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task TryAsync_Task_ThrowsException_ReturnsFailure()
    {
        var task = Task.FromException(new InvalidOperationException("async fail"));
        var result = await task.TryAsync();

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task TryAsync_Task_Null_ThrowsArgumentNullException()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => ((Task)null!).TryAsync());
    }

    [Fact]
    public async Task TryAsync_TaskOfT_Success_ReturnsValue()
    {
        var task = Task.FromResult("hello");
        var result = await task.TryAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal("hello", result.Value);
    }

    [Fact]
    public async Task TryAsync_TaskOfT_ThrowsException_ReturnsFailure()
    {
        var task = Task.FromException<string>(new ArgumentException("bad"));
        var result = await task.TryAsync();

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task TryAsync_TaskOfT_Null_ThrowsArgumentNullException()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            ((Task<string>)null!).TryAsync());
    }

    [Fact]
    public void Try_Func_ThrowsResultException_ReturnsContainedResult()
    {
        var innerResult = Result.Failure(HttpStatusCode.Conflict).WithError("key", "err");
        Func<int> func = () => throw new ResultException(innerResult);

        var result = func.Try();

        Assert.True(result.IsFailure);
        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        Assert.True(result.Errors.ContainsKey("key"));
    }

    [Fact]
    public async Task TryAsync_TaskOfT_ThrowsResultException_ReturnsContainedResult()
    {
        var innerResult = Result.Failure(HttpStatusCode.BadRequest).WithError("field", "invalid");
        var task = Task.FromException<string>(new ResultException(innerResult));

        var result = await task.TryAsync();

        Assert.True(result.IsFailure);
        Assert.True(result.Errors.ContainsKey("field"));
    }

    [Fact]
    public void ToResult_Exception_WithResultException_ExtractsResult()
    {
        var original = Result.Failure(HttpStatusCode.Forbidden).WithError("perm", "denied");
        var ex = new ResultException(original);

        var result = ex.ToResult();

        Assert.True(result.IsFailure);
        Assert.Equal(HttpStatusCode.Forbidden, result.StatusCode);
        Assert.True(result.Errors.ContainsKey("perm"));
    }

    [Fact]
    public void ToResult_Exception_ConvertsToFailure()
    {
        var ex = new InvalidOperationException("generic error");

        var result = ex.ToResult();

        Assert.True(result.IsFailure);
        Assert.NotNull(result.Exception);
    }

    [Fact]
    public void ToResult_Exception_Null_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((Exception)null!).ToResult());
    }

    [Fact]
    public void ToResult_String_WithProblemDetailsJson_ParsesCorrectly()
    {
        var json = """
            {"type":"https://tools.ietf.org/html/rfc7231#section-6.5.1","title":"Bad Request","status":400,"detail":"Invalid input","errors":{"field1":"error1"}}
            """;

        var result = json.ToResult();

        Assert.True(result.IsFailure);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.Equal("Bad Request", result.Title);
        Assert.Equal("Invalid input", result.Detail);
        Assert.True(result.Errors.TryGetValue("field1", out var entry));
        Assert.Equal("error1", entry.Values.ToString());
    }

    [Fact]
    public void ToResult_String_NotJson_CreatesDefaultFailure()
    {
        var message = "Something went wrong";

        var result = message.ToResult();

        Assert.True(result.IsFailure);
        Assert.Equal("Something went wrong", result.Title);
    }

    [Fact]
    public void ToResult_String_Null_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((string)null!).ToResult());
    }

    [Fact]
    public void ToErrors_String_WithProblemDetails_ReturnsElementCollection()
    {
        var json = """{"errors":{"name":"Name is required","age":"Must be 18+"}}""";
        var errors = json.ToErrors();

        Assert.True(errors.TryGetValue("name", out var nameEntry));
        Assert.Equal("Name is required", nameEntry.Values.ToString());
        Assert.True(errors.TryGetValue("age", out var ageEntry));
        Assert.Equal("Must be 18+", ageEntry.Values.ToString());
    }

    [Fact]
    public void ToErrors_String_NoErrors_ReturnsEmpty()
    {
        var json = """{"title":"OK"}""";
        var errors = json.ToErrors();

        Assert.True(errors.IsEmpty);
    }

    [Fact]
    public void ToErrors_String_NoJson_ReturnsEmpty()
    {
        var errors = "plain text".ToErrors();

        Assert.True(errors.IsEmpty);
    }

    [Fact]
    public void ToErrors_String_Null_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((string)null!).ToErrors());
    }

    [Fact]
    public void ToResult_ValidationException_ReturnsBadRequest()
    {
        var validationResult = new ValidationResult("error message", ["field1"]);
        var exception = new ValidationException(validationResult, null, null);

        var result = exception.ToResult();

        Assert.True(result.IsFailure);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.True(result.Errors.ContainsKey("field1"));
    }

    [Fact]
    public void ToResult_ValidationException_Null_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((ValidationException)null!).ToResult());
    }

    [Fact]
    public void ToResult_Validations_Success_ReturnsBadRequestWithErrors()
    {
        var validations = new List<ValidationResult>
        {
            new ValidationResult("Invalid email", ["email"]),
            new ValidationResult("Required", ["name"])
        };

        var result = validations.ToResult();

        Assert.True(result.IsFailure);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.True(result.Errors.ContainsKey("email"));
        Assert.True(result.Errors.ContainsKey("name"));
    }

    [Fact]
    public void ToResult_Validations_Null_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((IEnumerable<ValidationResult>)null!).ToResult());
    }

    [Fact]
    public void ToResult_Validations_Empty_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new List<ValidationResult>().ToResult());
    }
}
