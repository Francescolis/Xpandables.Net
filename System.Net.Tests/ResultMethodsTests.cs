using System.Collections;
using System.Net;
using System.Results;

namespace System.Net.Tests;

public sealed class ResultMethodsTests
{
    [Fact]
    public void Success_Default_ReturnsOk()
    {
        var result = Result.Success();

        Assert.True(result.IsSuccess);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
    }

    [Fact]
    public void Success_WithStatusCode_ReturnsSpecifiedStatusCode()
    {
        var result = Result.Success(HttpStatusCode.Created);

        Assert.Equal(HttpStatusCode.Created, result.StatusCode);
    }

    [Fact]
    public void Success_Typed_WithValue_ReturnsOkWithValue()
    {
        var result = Result.Success("test value");

        Assert.True(result.IsSuccess);
        Assert.Equal("test value", result.Value);
    }

    [Fact]
    public void Success_Typed_NullValue_ReturnsOkWithDefault()
    {
        var result = Result.Success<string>(null);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
    }

    [Fact]
    public void Success_Typed_WithStatusCode_ReturnsSpecifiedStatusCode()
    {
        var result = Result.Success(42, HttpStatusCode.Accepted);

        Assert.Equal(HttpStatusCode.Accepted, result.StatusCode);
        Assert.Equal(42, result.Value);
    }

    [Fact]
    public void Created_Untyped_ReturnsCreated()
    {
        var result = Result.Created();

        Assert.True(result.IsSuccess);
        Assert.Equal(HttpStatusCode.Created, result.StatusCode);
    }

    [Fact]
    public void Created_Typed_ReturnsCreatedWithValue()
    {
        var result = Result.Created("new resource");

        Assert.True(result.IsSuccess);
        Assert.Equal(HttpStatusCode.Created, result.StatusCode);
        Assert.Equal("new resource", result.Value);
    }

    [Fact]
    public void NoContent_Untyped_ReturnsNoContent()
    {
        var result = Result.NoContent();

        Assert.True(result.IsSuccess);
        Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
    }

    [Fact]
    public void NoContent_Typed_ReturnsNoContentWithDefault()
    {
        var result = Result.NoContent<int>();

        Assert.True(result.IsSuccess);
        Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
        Assert.Equal(0, result.Value);
    }

    [Fact]
    public void Accepted_Untyped_ReturnsAccepted()
    {
        var result = Result.Accepted();

        Assert.True(result.IsSuccess);
        Assert.Equal(HttpStatusCode.Accepted, result.StatusCode);
    }

    [Fact]
    public void Accepted_Typed_ReturnsAcceptedWithDefault()
    {
        var result = Result.Accepted<string>();

        Assert.True(result.IsSuccess);
        Assert.Equal(HttpStatusCode.Accepted, result.StatusCode);
        Assert.Null(result.Value);
    }

    [Fact]
    public void Failure_Default_ReturnsBadRequest()
    {
        var result = Result.Failure();

        Assert.True(result.IsFailure);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
    }

    [Fact]
    public void Failure_WithStatusCode_ReturnsSpecifiedStatusCode()
    {
        var result = Result.Failure(HttpStatusCode.Gone);

        Assert.Equal(HttpStatusCode.Gone, result.StatusCode);
    }

    [Fact]
    public void Failure_Typed_Default_ReturnsBadRequest()
    {
        var result = Result.Failure<string>();

        Assert.True(result.IsFailure);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
    }

    [Fact]
    public void Failure_Typed_WithStatusCode_ReturnsSpecifiedStatusCode()
    {
        var result = Result.Failure<int>(HttpStatusCode.Conflict);

        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
    }

    [Fact]
    public void NotFound_Untyped_ReturnsNotFoundWithError()
    {
        var result = Result.NotFound("user", "user not found");

        Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
        Assert.True(result.Errors.TryGetValue("user", out ElementEntry entry));
        Assert.Equal("user not found", entry.Values.ToString());
    }

    [Fact]
    public void NotFound_NullKey_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Result.NotFound(null!, "msg"));
    }

    [Fact]
    public void NotFound_NullMessage_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Result.NotFound("key", null!));
    }

    [Fact]
    public void NotFound_Typed_ReturnsNotFoundWithError()
    {
        var result = Result.NotFound<string>("id", "resource not found");

        Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
        Assert.True(result.Errors.ContainsKey("id"));
    }

    [Fact]
    public void NotFound_Typed_NullKey_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Result.NotFound<string>(null!, "msg"));
    }

    [Fact]
    public void NotFound_Typed_NullMessage_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Result.NotFound<string>("key", null!));
    }

    [Fact]
    public void Conflict_Untyped_ReturnsConflictWithError()
    {
        var result = Result.Conflict("item", "conflict occurred");

        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        Assert.True(result.Errors.TryGetValue("item", out ElementEntry entry));
        Assert.Equal("conflict occurred", entry.Values.ToString());
    }

    [Fact]
    public void Conflict_NullKey_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Result.Conflict(null!, "msg"));
    }

    [Fact]
    public void Conflict_NullMessage_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Result.Conflict("key", null!));
    }

    [Fact]
    public void Conflict_Typed_ReturnsConflictWithError()
    {
        var result = Result.Conflict<int>("version", "stale data");

        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        Assert.True(result.Errors.ContainsKey("version"));
    }

    [Fact]
    public void Conflict_Typed_NullKey_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Result.Conflict<int>(null!, "msg"));
    }

    [Fact]
    public void Conflict_Typed_NullMessage_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Result.Conflict<int>("key", null!));
    }

    [Fact]
    public void Unauthorized_Untyped_ReturnsUnauthorized()
    {
        var result = Result.Unauthorized();

        Assert.Equal(HttpStatusCode.Unauthorized, result.StatusCode);
        Assert.True(result.IsFailure);
    }

    [Fact]
    public void Unauthorized_Typed_ReturnsUnauthorized()
    {
        var result = Result.Unauthorized<string>();

        Assert.Equal(HttpStatusCode.Unauthorized, result.StatusCode);
        Assert.True(result.IsFailure);
    }

    [Fact]
    public void Forbidden_Untyped_ReturnsForbidden()
    {
        var result = Result.Forbidden();

        Assert.Equal(HttpStatusCode.Forbidden, result.StatusCode);
        Assert.True(result.IsFailure);
    }

    [Fact]
    public void Forbidden_Typed_ReturnsForbidden()
    {
        var result = Result.Forbidden<int>();

        Assert.Equal(HttpStatusCode.Forbidden, result.StatusCode);
        Assert.True(result.IsFailure);
    }

    [Fact]
    public void ServiceUnavailable_Untyped_ReturnsServiceUnavailable()
    {
        var result = Result.ServiceUnavailable();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, result.StatusCode);
        Assert.True(result.IsFailure);
    }

    [Fact]
    public void ServiceUnavailable_Typed_ReturnsServiceUnavailable()
    {
        var result = Result.ServiceUnavailable<string>();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, result.StatusCode);
        Assert.True(result.IsFailure);
    }

    [Fact]
    public void UnprocessableEntity_Untyped_Returns422()
    {
        var result = Result.UnprocessableEntity();

        Assert.Equal((HttpStatusCode)422, result.StatusCode);
        Assert.True(result.IsFailure);
    }

    [Fact]
    public void UnprocessableEntity_Typed_Returns422()
    {
        var result = Result.UnprocessableEntity<int>();

        Assert.Equal((HttpStatusCode)422, result.StatusCode);
        Assert.True(result.IsFailure);
    }

    [Fact]
    public void InternalServerError_Untyped_Returns500WithException()
    {
        var ex = new InvalidOperationException("server error");
        var result = Result.InternalServerError(ex);

        Assert.Equal(HttpStatusCode.InternalServerError, result.StatusCode);
        Assert.Same(ex, result.Exception);
    }

    [Fact]
    public void InternalServerError_NullException_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Result.InternalServerError(null!));
    }

    [Fact]
    public void InternalServerError_Typed_Returns500WithException()
    {
        var ex = new ArgumentException("bad arg");
        var result = Result.InternalServerError<string>(ex);

        Assert.Equal(HttpStatusCode.InternalServerError, result.StatusCode);
        Assert.Same(ex, result.Exception);
    }

    [Fact]
    public void InternalServerError_Typed_NullException_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => Result.InternalServerError<string>(null!));
    }
}
