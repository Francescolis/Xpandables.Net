using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Reflection;
using System.Results;

namespace System.Net.Tests;

public sealed class ResultExtensionsTests
{
    [Fact]
    public void Try_Func_Success_ReturnsValue()
    {
		Func<int> func = () => 42;
		Result<int> result = func.Try();

        Assert.True(result.IsSuccess);
        Assert.Equal(42, result.Value);
    }

    [Fact]
    public void Try_Func_ThrowsException_ReturnsFailure()
    {
        Func<int> func = () => throw new InvalidOperationException("oops");
		Result<int> result = func.Try();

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
		Task task = Task.CompletedTask;
		Result result = await task.TryAsync();

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task TryAsync_Task_ThrowsException_ReturnsFailure()
    {
        var task = Task.FromException(new InvalidOperationException("async fail"));
		Result result = await task.TryAsync();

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
		Task<string> task = Task.FromResult("hello");
		Result<string> result = await task.TryAsync();

        Assert.True(result.IsSuccess);
        Assert.Equal("hello", result.Value);
    }

    [Fact]
    public async Task TryAsync_TaskOfT_ThrowsException_ReturnsFailure()
    {
		Task<string> task = Task.FromException<string>(new ArgumentException("bad"));
		Result<string> result = await task.TryAsync();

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
		Result innerResult = Result.Failure(HttpStatusCode.Conflict).WithError("key", "err");
        Func<int> func = () => throw new ResultException(innerResult);

		Result<int> result = func.Try();

        Assert.True(result.IsFailure);
        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        Assert.True(result.Errors.ContainsKey("key"));
    }

    [Fact]
    public async Task TryAsync_TaskOfT_ThrowsResultException_ReturnsContainedResult()
    {
		Result innerResult = Result.Failure(HttpStatusCode.BadRequest).WithError("field", "invalid");
		Task<string> task = Task.FromException<string>(new ResultException(innerResult));

		Result<string> result = await task.TryAsync();

        Assert.True(result.IsFailure);
        Assert.True(result.Errors.ContainsKey("field"));
    }

    [Fact]
    public void ToResult_Exception_WithResultException_ExtractsResult()
    {
		Result original = Result.Failure(HttpStatusCode.Forbidden).WithError("perm", "denied");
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
        Assert.True(result.Errors.TryGetEntry("field1", out ElementEntry entry));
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
		ElementCollection errors = json.ToErrors();

        Assert.True(errors.TryGetEntry("name", out ElementEntry nameEntry));
        Assert.Equal("Name is required", nameEntry.Values.ToString());
        Assert.True(errors.TryGetEntry("age", out ElementEntry ageEntry));
        Assert.Equal("Must be 18+", ageEntry.Values.ToString());
    }

    [Fact]
    public void ToErrors_String_NoErrors_ReturnsEmpty()
    {
        var json = """{"title":"OK"}""";
		ElementCollection errors = json.ToErrors();

        Assert.True(errors.IsEmpty);
    }

    [Fact]
    public void ToErrors_String_NoJson_ReturnsEmpty()
    {
		ElementCollection errors = "plain text".ToErrors();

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

    [Fact]
    public void ToResult_MultipleValidationException_ReturnsBadRequestWithAllErrors()
    {
        var validations = new List<ValidationResult>
        {
            new ValidationResult("Invalid email", ["email"]),
            new ValidationResult("Required", ["name"])
        };
        var ex = new MultipleValidationException(validations);

        var result = ex.ToResult();

        Assert.True(result.IsFailure);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.True(result.Errors.ContainsKey("email"));
        Assert.True(result.Errors.ContainsKey("name"));
    }

    [Fact]
    public void ToResult_MultipleValidationException_SingleError_ReturnsBadRequest()
    {
        var validations = new List<ValidationResult>
        {
            new ValidationResult("Invalid email", ["email"])
        };
        var ex = new MultipleValidationException(validations);

        var result = ex.ToResult();

        Assert.True(result.IsFailure);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.True(result.Errors.ContainsKey("email"));
    }

    [Fact]
    public void ToResult_MultipleValidationException_NoMemberNames_ReturnsBadRequest()
    {
        var validations = new List<ValidationResult>
        {
            new ValidationResult("Global error")
        };
        var ex = new MultipleValidationException(validations);

        var result = ex.ToResult();

        Assert.True(result.IsFailure);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.True(result.Errors.IsEmpty);
    }

    [Fact]
    public void ToResult_Exception_MultipleValidationException_ReturnsBadRequest()
    {
        var validations = new List<ValidationResult>
        {
            new ValidationResult("Invalid email", ["email"]),
            new ValidationResult("Required", ["name"])
        };
        Exception ex = new MultipleValidationException(validations);

        var result = ex.ToResult();

        Assert.True(result.IsFailure);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.True(result.Errors.ContainsKey("email"));
        Assert.True(result.Errors.ContainsKey("name"));
    }

    [Fact]
    public void Try_Action_Success_ReturnsSuccess()
    {
        bool executed = false;
        Action action = () => executed = true;

        Result result = action.Try();

        Assert.True(result.IsSuccess);
        Assert.True(executed);
    }

    [Fact]
    public void Try_Action_Throws_ReturnsFailure()
    {
        Action action = () => throw new InvalidOperationException("oops");

        Result result = action.Try();

        Assert.True(result.IsFailure);
        Assert.IsType<InvalidOperationException>(result.Exception);
    }

    [Fact]
    public void Try_Action_ThrowsResultException_ReturnsCarriedResult()
    {
        Action action = () => throw new ResultException(Result.Failure(HttpStatusCode.Conflict));

        Result result = action.Try();

        Assert.True(result.IsFailure);
        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
    }

    [Fact]
    public void Try_Action_Null_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((Action)null!).Try());
    }

    [Fact]
    public void Try_ActionOfT_PassesArgument_ReturnsSuccess()
    {
        int received = 0;
        Action<int> action = value => received = value;

        Result result = action.Try(7);

        Assert.True(result.IsSuccess);
        Assert.Equal(7, received);
    }

    [Fact]
    public void Try_ActionOfT_Throws_ReturnsFailure()
    {
        Action<string> action = value => throw new ArgumentException(value);

        Result result = action.Try("bad");

        Assert.True(result.IsFailure);
        Assert.IsType<ArgumentException>(result.Exception);
    }

    [Fact]
    public void Try_ActionOfT_Null_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((Action<int>)null!).Try(1));
    }

    [Fact]
    public void ToResult_String_ProblemDetails_ParsesErrorsAndExtensionsOfEveryKind()
    {
        const string json = """
            {"title":"T","status":409,"detail":"D","traceId":"abc","count":3,"flag":true,"nested":{"a":1},
             "tags":["x",2,""],"blank":" ","nothing":null,
             "errors":{"name":["required","",5],"age":"too young","bad":7,"  ":"ignored"}}
            """;

        Result result = json.ToResult();

        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        Assert.Equal(5, result.Extensions.Count);
        Assert.Equal("abc", ValuesOf(result.Extensions, "traceId"));
        Assert.Equal("3", ValuesOf(result.Extensions, "count"));
        Assert.Equal("true", ValuesOf(result.Extensions, "flag"));
        Assert.Equal("""{"a":1}""", ValuesOf(result.Extensions, "nested"));
        Assert.Equal("x|2", ValuesOf(result.Extensions, "tags"));
        Assert.Equal(2, result.Errors.Count);
        Assert.Equal("required", ValuesOf(result.Errors, "name"));
        Assert.Equal("too young", ValuesOf(result.Errors, "age"));
    }

    private static string ValuesOf(ElementCollection collection, string key) =>
        collection.TryGetEntry(key, out ElementEntry? entry)
            ? string.Join("|", entry.Values.ToArray())
            : "<missing>";

    // The decision is read once into a static field, so it is tested through the helper that computes it
    // rather than through ToResult(Exception), which would depend on the test machine's environment.
    [Theory]
    [InlineData(null, null, false)]
    [InlineData("Development", null, true)]
    [InlineData(null, "Development", true)]
    [InlineData("development", null, true)]
    [InlineData("Production", null, false)]
    [InlineData(null, "Staging", false)]
    [InlineData("Production", "Development", false)]
    public void IsDevelopmentEnvironment_DefaultsToProductionWhenUnset(string? dotnet, string? aspnetcore, bool expected)
    {
        MethodInfo method = typeof(ResultExtensions).GetMethod(
            "IsDevelopmentEnvironment", BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.NotNull(method);

        Assert.Equal(expected, (bool)method.Invoke(null, [dotnet, aspnetcore])!);
    }
}
