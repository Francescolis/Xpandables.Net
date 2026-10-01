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
        var validationResult = new ValidationResult("Error");
        var ex = new ValidationException(validationResult, null, null);

		ElementCollection entries = ex.GetElementEntries();

        // An error that names no member used to be dropped.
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

    public static TheoryData<Exception, HttpStatusCode> ExceptionToStatusCode => new()
    {
        { new HttpRequestException("m", null, HttpStatusCode.Conflict), HttpStatusCode.Conflict },
        { new HttpRequestException("m", null, HttpStatusCode.BadGateway), HttpStatusCode.BadGateway },
        { new HttpRequestException("m"), HttpStatusCode.InternalServerError },
        { new ArgumentException("bad arg"), HttpStatusCode.BadRequest },
        { new ArgumentNullException("param"), HttpStatusCode.BadRequest },
        { new ArgumentOutOfRangeException("param"), HttpStatusCode.BadRequest },
        { new ValidationException("invalid"), HttpStatusCode.BadRequest },
        { new FormatException(), HttpStatusCode.BadRequest },
        { new AuthenticationException(), HttpStatusCode.Unauthorized },
        { new UnauthorizedAccessException(), HttpStatusCode.Forbidden },
        { new SecurityException(), HttpStatusCode.Forbidden },
        { new KeyNotFoundException(), HttpStatusCode.NotFound },
        { new FileNotFoundException("file missing"), HttpStatusCode.NotFound },
        { new DirectoryNotFoundException(), HttpStatusCode.NotFound },
        { new NotSupportedException(), HttpStatusCode.MethodNotAllowed },
        { new TimeoutException(), HttpStatusCode.RequestTimeout },
        { new InvalidDataException(), HttpStatusCode.UnprocessableContent },
        { new NotImplementedException(), HttpStatusCode.NotImplemented },
        { new OperationCanceledException("m", new TimeoutException()), HttpStatusCode.GatewayTimeout },
        { new TaskCanceledException("m", new TimeoutException()), HttpStatusCode.GatewayTimeout },
        { new OperationCanceledException(), (HttpStatusCode)499 },
        { new TaskCanceledException(), (HttpStatusCode)499 },
        { new InvalidOperationException(), HttpStatusCode.InternalServerError },
        { new IOException(), HttpStatusCode.InternalServerError },
        { new SynchronizationLockException(), HttpStatusCode.InternalServerError },
        { new InvalidProgramException(), HttpStatusCode.InternalServerError },
        { new System.Net.WebException(), HttpStatusCode.InternalServerError },
        { new System.Data.DuplicateNameException(), HttpStatusCode.InternalServerError },
        { new Exception(), HttpStatusCode.InternalServerError },
        // Review Focus 4: a domain subclass maps through its BCL base type.
        { new OrderNotFoundException(), HttpStatusCode.NotFound },
    };

    private sealed class OrderNotFoundException : KeyNotFoundException;

    [Theory]
    [MemberData(nameof(ExceptionToStatusCode))]
    public void GetHttpStatusCode_MapsExceptionToStatusCode(Exception exception, HttpStatusCode expected)
    {
        HttpStatusCode statusCode = exception.GetHttpStatusCode();

        Assert.Equal(expected, statusCode);
    }

    [Fact]
    public void GetHttpStatusCode_NullException_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ((Exception)null!).GetHttpStatusCode());
    }

    [Fact]
    public void GetElementEntries_MalformedJsonInMessage_ReturnsEmpty()
    {
        var ex = new InvalidOperationException("{not json}");

        ElementCollection entries = ex.GetElementEntries();

        Assert.True(entries.IsEmpty);
    }
}
