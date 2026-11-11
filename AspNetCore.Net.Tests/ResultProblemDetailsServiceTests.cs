namespace AspNetCore.Net.Tests;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using System.Reflection;
using System.Results;

public sealed class ResultProblemDetailsServiceTests
{
    [Fact]
    public async Task TryWriteAsync_ThrowsArgumentNullException_WhenContextIsNull()
    {
		IProblemDetailsWriter[] writers = Array.Empty<IProblemDetailsWriter>();
        var sut = new ResultProblemDetailsService(writers);

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            sut.TryWriteAsync(null!).AsTask());
    }

    [Fact]
    public async Task TryWriteAsync_ReturnsFalse_WhenNoWriterCanHandle()
    {
		IProblemDetailsWriter[] writers = Array.Empty<IProblemDetailsWriter>();
        var sut = new ResultProblemDetailsService(writers);
        var context = new DefaultHttpContext();
		ServiceProvider services = new ServiceCollection()
            .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment())
            .BuildServiceProvider();
        context.RequestServices = services;
        var pdContext = new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails()
        };

        var result = await sut.TryWriteAsync(pdContext);

        Assert.False(result);
    }

    [Fact]
    public async Task TryWriteAsync_ReturnsTrue_WhenWriterCanHandle()
    {
        var writer = new TestProblemDetailsWriter(canWrite: true);
        var sut = new ResultProblemDetailsService([writer]);
        var context = new DefaultHttpContext();
		ServiceProvider services = new ServiceCollection()
            .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment())
            .BuildServiceProvider();
        context.RequestServices = services;
        var pdContext = new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails()
        };

        var result = await sut.TryWriteAsync(pdContext);

        Assert.True(result);
        Assert.True(writer.WasCalled);
    }

    [Fact]
    public async Task TryWriteAsync_SelectsFirstWriter_ThatCanHandle()
    {
        var writer1 = new TestProblemDetailsWriter(canWrite: false);
        var writer2 = new TestProblemDetailsWriter(canWrite: true);
        var writer3 = new TestProblemDetailsWriter(canWrite: true);
        var sut = new ResultProblemDetailsService([writer1, writer2, writer3]);
        var context = new DefaultHttpContext();
		ServiceProvider services = new ServiceCollection()
            .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment())
            .BuildServiceProvider();
        context.RequestServices = services;
        var pdContext = new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails()
        };

        var result = await sut.TryWriteAsync(pdContext);

        Assert.True(result);
        Assert.False(writer1.WasCalled);
        Assert.True(writer2.WasCalled);
        Assert.False(writer3.WasCalled);
    }

    [Fact]
    public async Task TryWriteAsync_SetsResponseStatusCode_FromProblemDetails()
    {
        var writer = new TestProblemDetailsWriter(canWrite: true);
        var sut = new ResultProblemDetailsService([writer]);
        var context = new DefaultHttpContext();
		ServiceProvider services = new ServiceCollection()
            .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment())
            .BuildServiceProvider();
        context.RequestServices = services;
        var pdContext = new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails { Status = 400 }
        };

        await sut.TryWriteAsync(pdContext);

        Assert.Equal(400, context.Response.StatusCode);
    }

    [Fact]
    public async Task TryWriteAsync_SetsCacheControlHeaders()
    {
        var writer = new TestProblemDetailsWriter(canWrite: true);
        var sut = new ResultProblemDetailsService([writer]);
        var context = new DefaultHttpContext();
		ServiceProvider services = new ServiceCollection()
            .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment())
            .BuildServiceProvider();
        context.RequestServices = services;
        var pdContext = new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails { Status = 400 }
        };

        await sut.TryWriteAsync(pdContext);

        Assert.Equal("no-cache, no-store, must-revalidate", context.Response.Headers.CacheControl);
        Assert.Equal("no-cache", context.Response.Headers.Pragma);
    }

    [Fact]
    public async Task WriteAsync_ThrowsInvalidOperationException_WhenNoWriterFound()
    {
		IProblemDetailsWriter[] writers = Array.Empty<IProblemDetailsWriter>();
        var sut = new ResultProblemDetailsService(writers);
        var context = new DefaultHttpContext();
		ServiceProvider services = new ServiceCollection()
            .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment())
            .BuildServiceProvider();
        context.RequestServices = services;
        var pdContext = new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails()
        };

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.WriteAsync(pdContext).AsTask());
        Assert.Equal("Unable to find a registered `IProblemDetailsWriter` that can write to the given context.", exception.Message);
    }

    [Fact]
    public async Task WriteAsync_DoesNotThrow_WhenWriterFound()
    {
        var writer = new TestProblemDetailsWriter(canWrite: true);
        var sut = new ResultProblemDetailsService([writer]);
        var context = new DefaultHttpContext();
		ServiceProvider services = new ServiceCollection()
            .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment())
            .BuildServiceProvider();
        context.RequestServices = services;
        var pdContext = new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails()
        };

        await sut.WriteAsync(pdContext);

        Assert.True(writer.WasCalled);
    }

    [Fact]
    public async Task TryWriteAsync_WhenExceptionIsPresent_ConvertsExceptionToResult()
    {
        var writer = new TestProblemDetailsWriter(canWrite: true);
        var sut = new ResultProblemDetailsService([writer]);
        var context = new DefaultHttpContext();
		ServiceProvider services = new ServiceCollection()
            .AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment { EnvironmentName = Environments.Development })
            .BuildServiceProvider();
        context.RequestServices = services;
        var pdContext = new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails { Status = 500 },
            Exception = new InvalidOperationException("test error")
        };

        await sut.TryWriteAsync(pdContext);

        Assert.NotNull(pdContext.ProblemDetails.Detail);
        Assert.Equal(500, pdContext.ProblemDetails.Status);
    }

    [Fact] // A2: ASP.NET Core's exception handler supplies Status = 500 with the exception; the status counted as populated details
    public async Task TryWriteAsync_ExceptionHandlerProblem_TakesTheExceptionStatus()
    {
        (ProblemDetails problem, HttpContext context) = await WriteAsync(new ProblemDetails { Status = 500 }, new ResultException(Result.Failure(HttpStatusCode.NotFound)));

        Assert.Equal(404, problem.Status);
        Assert.Equal(404, context.Response.StatusCode);
    }

    [Fact] // A2: the service lacked the middleware's unwrapping and binding branches
    public async Task TryWriteAsync_WrappedOrBindingException_IsMappedAsByTheMiddleware()
    {
        (ProblemDetails wrapped, _) = await WriteAsync(new ProblemDetails { Status = 500 }, new TargetInvocationException(new ResultException(Result.Failure(HttpStatusCode.NotFound))));
        (ProblemDetails binding, _) = await WriteAsync(new ProblemDetails { Status = 500 }, new BadHttpRequestException("Required parameter \"int id\" was not provided from query string."));

        Assert.Equal(404, wrapped.Status);
        Assert.Equal(400, binding.Status);
    }

    [Fact] // final review: ExceptionHandlerOptions.StatusCodeSelector or an IExceptionHandler chose 409; the mapping overrode it
    public async Task TryWriteAsync_StatusChosenByTheApplication_IsKept()
    {
        (ProblemDetails problem, HttpContext context) = await WriteAsync(new ProblemDetails { Status = 409 }, new ResultException(Result.Failure(HttpStatusCode.NotFound)));

        Assert.Equal(409, problem.Status);
        Assert.Equal(409, context.Response.StatusCode);
    }

    [Fact] // A2 review focus: a problem the application described is its own
    public async Task TryWriteAsync_ProblemWithATitle_IsKept()
    {
        (ProblemDetails problem, _) = await WriteAsync(new ProblemDetails { Status = 500, Title = "Custom" }, new ResultException(Result.Failure(HttpStatusCode.NotFound)));

        Assert.Equal(500, problem.Status);
        Assert.Equal("Custom", problem.Title);
    }

    [Fact] // the registered mapper decides the status of the exception handler's problem
    public async Task TryWriteAsync_RegisteredMapper_DecidesTheStatus()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IExceptionStatusMapper>(new ConflictMapper());
        var sut = new ResultProblemDetailsService([new TestProblemDetailsWriter(canWrite: true)]);
        var context = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        var pdContext = new ProblemDetailsContext { HttpContext = context, ProblemDetails = new ProblemDetails { Status = 500 }, Exception = new InvalidOperationException("boom") };

        await sut.TryWriteAsync(pdContext);

        Assert.Equal(409, pdContext.ProblemDetails.Status);
        Assert.Equal(409, context.Response.StatusCode);
    }

    [Fact] // a mapper answering a redirect: its status, no problem details
    public async Task TryWriteAsync_MapperGivingARedirect_SetsTheStatusAndWritesNoProblem()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IExceptionStatusMapper>(new FixedStatusMapper(HttpStatusCode.SeeOther));
        var writer = new TestProblemDetailsWriter(canWrite: true);
        var sut = new ResultProblemDetailsService([writer]);
        var context = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        var pdContext = new ProblemDetailsContext { HttpContext = context, ProblemDetails = new ProblemDetails { Status = 500 }, Exception = new InvalidOperationException("moved") };

        bool written = await sut.TryWriteAsync(pdContext);

        Assert.True(written);
        Assert.Equal(StatusCodes.Status303SeeOther, context.Response.StatusCode);
        Assert.False(writer.WasCalled);
        Assert.Null(context.Response.ContentType);
        Assert.False(context.Response.Headers.ContainsKey("Cache-Control"));
    }

    private sealed class FixedStatusMapper(HttpStatusCode status) : IExceptionStatusMapper
    {
        public bool TryGetStatusCode(Exception exception, out HttpStatusCode statusCode)
        {
            statusCode = status;
            return true;
        }
    }

    [Theory] // a cancellation is a 499 when the request was aborted, else a server failure
    [InlineData(true, 499)]
    [InlineData(false, 500)]
    public async Task TryWriteAsync_Cancellation_Is499OnlyWhenTheRequestWasAborted(bool aborted, int expected)
    {
        var sut = new ResultProblemDetailsService([new TestProblemDetailsWriter(canWrite: true)]);
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
        context.RequestAborted = new CancellationToken(aborted);
        var pdContext = new ProblemDetailsContext { HttpContext = context, ProblemDetails = new ProblemDetails { Status = 500 }, Exception = new OperationCanceledException() };

        await sut.TryWriteAsync(pdContext);

        Assert.Equal(expected, pdContext.ProblemDetails.Status);
    }

    private sealed class ConflictMapper : IExceptionStatusMapper
    {
        public bool TryGetStatusCode(Exception exception, out HttpStatusCode statusCode)
        {
            statusCode = HttpStatusCode.Conflict;
            return true;
        }
    }

    private static async Task<(ProblemDetails Problem, HttpContext Context)> WriteAsync(ProblemDetails problemDetails, Exception exception)
    {
        var sut = new ResultProblemDetailsService([new TestProblemDetailsWriter(canWrite: true)]);
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
        var pdContext = new ProblemDetailsContext { HttpContext = context, ProblemDetails = problemDetails, Exception = exception };

        await sut.TryWriteAsync(pdContext);

        return (pdContext.ProblemDetails, context);
    }

    private sealed class TestProblemDetailsWriter : IProblemDetailsWriter
    {
        private readonly bool _canWrite;
        public bool WasCalled { get; private set; }

        public TestProblemDetailsWriter(bool canWrite) => _canWrite = canWrite;

        public bool CanWrite(ProblemDetailsContext context) => _canWrite;

        public ValueTask WriteAsync(ProblemDetailsContext context)
        {
            WasCalled = true;
            return ValueTask.CompletedTask;
        }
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
