using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security;
using System.Security.Authentication;

namespace System.Tests;

public sealed class ExceptionExtensionsTests
{
    [Fact]
    public void GetFullExceptionMessage_SingleException_ReturnsMessage()
    {
        var ex = new InvalidOperationException("single error");

        var msg = ex.GetFullExceptionMessage();

        Assert.Equal($"single error{Environment.NewLine}", msg);
    }

    [Fact]
    public void GetFullExceptionMessage_ChainedExceptions_ReturnsAllMessages()
    {
        var inner = new ArgumentException("inner message");
        var outer = new InvalidOperationException("outer message", inner);

        var msg = outer.GetFullExceptionMessage();

        Assert.Contains("outer message", msg);
        Assert.Contains("inner message", msg);
    }

    [Fact]
    public void GetFullExceptionMessage_NullException_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((Exception)null!).GetFullExceptionMessage());
    }

    [Fact]
    public void GetFullExceptionMessage_MultipleLevels_ReturnsAll()
    {
        var level3 = new FormatException("level3");
        var level2 = new InvalidOperationException("level2", level3);
        var level1 = new ArgumentException("level1", level2);

        var msg = level1.GetFullExceptionMessage();

        Assert.Contains("level1", msg);
        Assert.Contains("level2", msg);
        Assert.Contains("level3", msg);
    }

    [Fact]
    public void GetElementEntries_ValidationException_ReturnsEntries()
    {
        var validationResult = new ValidationResult("Invalid field", ["field1"]);
        var ex = new ValidationException(validationResult, null, null);

		ElementCollection entries = ex.GetElementEntries();

        Assert.True(entries.TryGetEntry("field1", out ElementEntry entry));
        Assert.Equal("Invalid field", entry.Values.ToString());
    }

    [Fact]
    public void GetElementEntries_ValidationException_NoMembers_KeepsTheErrorAtTheObjectLevel()
    {
        // An error that names no member used to be dropped.
        var validationResult = new ValidationResult("Error");
        var ex = new ValidationException(validationResult, null, null);

		ElementCollection entries = ex.GetElementEntries();

        ElementEntry entry = Assert.Single(entries);
        Assert.Equal(ValidationResultExtensions.ObjectLevelKey, entry.Key);
        Assert.Equal("Error", entry.Values.ToString());
    }

    [Fact]
    public void GetElementEntries_NullException_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((Exception)null!).GetElementEntries());
    }

    [Fact]
    public void GetElementEntries_ExceptionWithJsonInMessage_ReturnsEntries()
    {
        var json = """{"errors":{"name":"Name required"}}""";
        var ex = new InvalidOperationException($"Something failed: {json}");

		ElementCollection entries = ex.GetElementEntries();

        Assert.True(entries.TryGetEntry("name", out ElementEntry entry));
        Assert.Equal("Name required", entry.Values.ToString());
    }

    [Fact]
    public void GetElementEntries_ExceptionWithoutJson_ReturnsEmpty()
    {
        var ex = new InvalidOperationException("plain message");

		ElementCollection entries = ex.GetElementEntries();

        Assert.True(entries.IsEmpty);
    }

    [Fact]
    public void GetElementEntries_AggregateException_FlattensAndCollects()
    {
        var inner1 = new ValidationException(new ValidationResult("Err1", ["field1"]), null, null);
        var inner2 = new ValidationException(new ValidationResult("Err2", ["field2"]), null, null);
        var aggregate = new AggregateException(inner1, inner2);

		ElementCollection entries = aggregate.GetElementEntries();

        Assert.True(entries.TryGetEntry("field1", out _));
        Assert.True(entries.TryGetEntry("field2", out _));
    }

    [Fact]
    public void GetElementEntries_JsonWithArrayValues_CollectsEntries()
    {
        var json = """{"errors":{"roles":["admin","user"]}}""";
        var ex = new InvalidOperationException(json);

		ElementCollection entries = ex.GetElementEntries();

        Assert.True(entries.TryGetEntry("roles", out ElementEntry entry));
        Assert.Equal(2, entry.Values.Count);
    }

    [Fact]
    public void GetElementEntries_MultipleValidationException_ReturnsEntries()
    {
        var validationResults = new List<ValidationResult>
        {
            new ValidationResult("Invalid email", ["email"]),
            new ValidationResult("Required", ["name"])
        };
        var ex = new MultipleValidationException(validationResults);

        ElementCollection entries = ex.GetElementEntries();

        Assert.True(entries.TryGetEntry("email", out ElementEntry emailEntry));
        Assert.Equal("Invalid email", emailEntry.Values.ToString());
        Assert.True(entries.TryGetEntry("name", out ElementEntry nameEntry));
        Assert.Equal("Required", nameEntry.Values.ToString());
    }

    [Fact]
    public void GetElementEntries_MultipleValidationException_NullMemberNames_KeepsTheErrorAtTheObjectLevel()
    {
        var validationResults = new List<ValidationResult>
        {
            new ValidationResult("Global error")
        };
        var ex = new MultipleValidationException(validationResults);

        ElementCollection entries = ex.GetElementEntries();

        ElementEntry entry = Assert.Single(entries);
        Assert.Equal(ValidationResultExtensions.ObjectLevelKey, entry.Key);
        Assert.Equal("Global error", entry.Values.ToString());
    }

    [Fact]
    public void GetHttpStatusCode_ArgumentNullException_ReturnsBadRequest()
    {
        var ex = new ArgumentNullException("param");

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.BadRequest, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_ArgumentException_ReturnsBadRequest()
    {
        var ex = new ArgumentException("bad arg");

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.BadRequest, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_ValidationException_ReturnsBadRequest()
    {
        var ex = new ValidationException("invalid");

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.BadRequest, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_UnauthorizedAccessException_ReturnsUnauthorized()
    {
        var ex = new UnauthorizedAccessException();

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_AuthenticationException_ReturnsUnauthorized()
    {
        var ex = new AuthenticationException();

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_SecurityException_ReturnsForbidden()
    {
        var ex = new SecurityException();

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.Forbidden, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_FileNotFoundException_ReturnsNotFound()
    {
        var ex = new FileNotFoundException("file missing");

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.NotFound, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_KeyNotFoundException_ReturnsNotFound()
    {
        var ex = new KeyNotFoundException();

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.NotFound, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_NotSupportedException_ReturnsMethodNotAllowed()
    {
        var ex = new NotSupportedException();

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.MethodNotAllowed, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_TimeoutException_ReturnsRequestTimeout()
    {
        var ex = new TimeoutException();

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.RequestTimeout, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_IOException_ReturnsConflict()
    {
        var ex = new IOException();

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.Conflict, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_InvalidOperationException_ReturnsInternalServerError()
    {
        var ex = new InvalidOperationException();

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.InternalServerError, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_NotImplementedException_ReturnsNotImplemented()
    {
        var ex = new NotImplementedException();

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.NotImplemented, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_TaskCanceledException_ReturnsGatewayTimeout()
    {
        var ex = new TaskCanceledException();

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.GatewayTimeout, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_OperationCanceledException_ReturnsGatewayTimeout()
    {
        var ex = new OperationCanceledException();

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.GatewayTimeout, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_NullException_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((Exception)null!).GetHttpStatusCode());
    }

    [Fact]
    public void GetHttpStatusCode_UnknownException_ReturnsInternalServerError()
    {
        var ex = new InvalidDataException();

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal((HttpStatusCode)422, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_FormatException_ReturnsBadRequest()
    {
        var ex = new FormatException();

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.BadRequest, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_WebException_ReturnsBadGateway()
    {
        var ex = new System.Net.WebException();

		HttpStatusCode statusCode = ex.GetHttpStatusCode();

        Assert.Equal(HttpStatusCode.BadGateway, statusCode);
    }
}
