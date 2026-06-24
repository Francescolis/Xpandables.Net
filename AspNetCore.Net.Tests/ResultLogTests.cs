namespace AspNetCore.Net.Tests;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using System.Reflection;

public sealed class ResultLogTests
{
    private static readonly Type s_resultLogType = typeof(ResultMiddleware)
        .Assembly
        .GetType("Microsoft.AspNetCore.Http.ResultLog")!;

    [Fact]
    public void CategoryName_IsResultMiddleware()
    {
        var field = s_resultLogType
            .GetField("CategoryName", BindingFlags.NonPublic | BindingFlags.Static)!;

        var value = field.GetValue(null);

        Assert.Equal("ResultMiddleware", value);
    }

    [Fact]
    public void LogResultFailure_DoesNotThrow()
    {
        var method = s_resultLogType
            .GetMethod("LogResultFailure", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        var logger = NullLogger.Instance;
        var exception = Record.Exception(() =>
            method.Invoke(null, [logger, "GET", "/test", HttpStatusCode.BadRequest, "error occurred"]));

        Assert.Null(exception);
    }

    [Fact]
    public void LogResultFailure_AcceptsNullErrorMessage()
    {
        var method = s_resultLogType
            .GetMethod("LogResultFailure", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        var logger = NullLogger.Instance;
        var exception = Record.Exception(() =>
            method.Invoke(null, [logger, "POST", "/api", HttpStatusCode.InternalServerError, null]));

        Assert.Null(exception);
    }

    [Fact]
    public void LogUnhandledException_DoesNotThrow()
    {
        var method = s_resultLogType
            .GetMethod("LogUnhandledException", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        var logger = NullLogger.Instance;
        var exception = Record.Exception(() =>
            method.Invoke(null, [logger, "GET", "/fail", new InvalidOperationException("test")]));

        Assert.Null(exception);
    }

    [Fact]
    public void LogResultCompleted_DoesNotThrow()
    {
        var method = s_resultLogType
            .GetMethod("LogResultCompleted", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        var logger = NullLogger.Instance;
        var exception = Record.Exception(() =>
            method.Invoke(null, [logger, "GET", "/ok", HttpStatusCode.OK]));

        Assert.Null(exception);
    }

    [Fact]
    public void AllLogMethodsHaveLoggerMessageAttribute()
    {
        var methods = s_resultLogType
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Where(m => m.Name.StartsWith("Log", StringComparison.Ordinal));

        foreach (var method in methods)
        {
            var attribute = method.GetCustomAttribute(
                typeof(LoggerMessageAttribute), false);
            Assert.NotNull(attribute);
        }
    }

    [Fact]
    public void LogResultFailure_HasEventIdOne()
    {
        var method = s_resultLogType
            .GetMethod("LogResultFailure", BindingFlags.NonPublic | BindingFlags.Static)!;
        var attr = method.GetCustomAttribute<LoggerMessageAttribute>(false);

        Assert.NotNull(attr);
        Assert.Equal(1, attr.EventId);
        Assert.Equal(LogLevel.Warning, attr.Level);
    }

    [Fact]
    public void LogUnhandledException_HasEventIdTwo()
    {
        var method = s_resultLogType
            .GetMethod("LogUnhandledException", BindingFlags.NonPublic | BindingFlags.Static)!;
        var attr = method.GetCustomAttribute<LoggerMessageAttribute>(false);

        Assert.NotNull(attr);
        Assert.Equal(2, attr.EventId);
        Assert.Equal(LogLevel.Error, attr.Level);
    }

    [Fact]
    public void LogResultCompleted_HasEventIdThree()
    {
        var method = s_resultLogType
            .GetMethod("LogResultCompleted", BindingFlags.NonPublic | BindingFlags.Static)!;
        var attr = method.GetCustomAttribute<LoggerMessageAttribute>(false);

        Assert.NotNull(attr);
        Assert.Equal(3, attr.EventId);
        Assert.Equal(LogLevel.Debug, attr.Level);
    }
}
