using System.Net;
using System.Results;

namespace System.Net.Tests;

public sealed class ResultExceptionTests
{
    [Fact]
    public void Constructor_WithResult_ContainsResult()
    {
        var result = Result.Failure(HttpStatusCode.BadRequest);
        var ex = new ResultException(result);

        Assert.Same(result, ex.Result);
    }

    [Fact]
    public void Constructor_WithResult_Null_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new ResultException((Result)null!));
    }

    [Fact]
    public void Constructor_WithResult_SuccessResult_ThrowsInvalidOperationException()
    {
        var result = Result.Success();

        Assert.Throws<InvalidOperationException>(() => new ResultException(result));
    }

    [Fact]
    public void Constructor_WithResult_Message_ContainsResult()
    {
        var result = Result.Failure(HttpStatusCode.Conflict);
        var ex = new ResultException("custom message", result);

        Assert.Same(result, ex.Result);
        Assert.Equal("custom message", ex.Message);
    }

    [Fact]
    public void Constructor_WithResult_Message_NullResult_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new ResultException("msg", (Result)null!));
    }

    [Fact]
    public void Constructor_WithResult_Message_SuccessResult_ThrowsInvalidOperationException()
    {
        var result = Result.Success();

        Assert.Throws<InvalidOperationException>(() => new ResultException("msg", (Result)result));
    }

    [Fact]
    public void Constructor_WithResult_Message_InnerException_ContainsAll()
    {
        var inner = new InvalidOperationException("inner");
        var result = Result.Failure(HttpStatusCode.InternalServerError);
        var ex = new ResultException("custom", result, inner);

        Assert.Same(result, ex.Result);
        Assert.Equal("custom", ex.Message);
        Assert.Same(inner, ex.InnerException);
    }

    [Fact]
    public void Constructor_WithResult_Message_InnerException_NullResult_ThrowsArgumentNullException()
    {
        var inner = new Exception();
        Assert.Throws<ArgumentNullException>(() => new ResultException("msg", null!, inner));
    }

    [Fact]
    public void Constructor_WithResult_Message_InnerException_SuccessResult_ThrowsInvalidOperationException()
    {
        var result = Result.Success();
        var inner = new Exception();

        Assert.Throws<InvalidOperationException>(() => new ResultException("msg", result, inner));
    }

    [Fact]
    public void DefaultConstructor_ThrowsNotSupportedException()
    {
        Assert.Throws<NotSupportedException>(() => new ResultException());
    }

    [Fact]
    public void Constructor_MessageOnly_ThrowsNotSupportedException()
    {
        Assert.Throws<NotSupportedException>(() => new ResultException("message"));
    }

    [Fact]
    public void Constructor_MessageAndInner_ThrowsNotSupportedException()
    {
        Assert.Throws<NotSupportedException>(() => new ResultException("msg", new Exception()));
    }

    [Fact]
    public void ToString_ContainsResultInformation()
    {
        var result = Result.Failure(HttpStatusCode.BadRequest).WithError("field", "error");
        var ex = new ResultException(result);

        var str = ex.ToString();

        Assert.Contains("BadRequest", str);
        Assert.Contains(result.ToString()!, str);
    }

    [Fact]
    public void Message_ContainsStatusCode()
    {
        var result = Result.Failure(HttpStatusCode.NotFound);
        var ex = new ResultException(result);

        Assert.Contains("NotFound", ex.Message);
    }
}
