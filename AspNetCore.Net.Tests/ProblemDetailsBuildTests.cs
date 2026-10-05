namespace AspNetCore.Net.Tests;

using System.Net;
using System.Results;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

/// <summary>
/// A failure's problem details: validation problem details only for a failure carrying errors, every member filled as
/// the result and the request say, built once.
/// </summary>
public sealed class ProblemDetailsBuildTests
{
	private static DefaultHttpContext Context(string environment = "Production")
	{
		var context = new DefaultHttpContext
		{
			RequestServices = new ServiceCollection()
				.AddSingleton<IWebHostEnvironment>(new Environment { EnvironmentName = environment })
				.BuildServiceProvider(),
		};
		context.Request.Path = "/orders/7";
		return context;
	}

	[Theory]
	[InlineData(HttpStatusCode.NotFound)]
	[InlineData(HttpStatusCode.Conflict)]
	[InlineData(HttpStatusCode.Unauthorized)]
	public void FailureWithoutErrors_IsPlainProblemDetails(HttpStatusCode status)
	{
		ProblemDetails problem = Result.Failure(status).WithTitle("Nope").ToProblemDetails(Context());

		Assert.IsType<ProblemDetails>(problem);
		Assert.Equal("Nope", problem.Title);
		Assert.Equal((int)status, problem.Status);
		Assert.Equal(status.Detail, problem.Detail);
		Assert.Equal("/orders/7", problem.Instance);
		Assert.Equal($"https://httpstatuses.io/{(int)status}", problem.Type);
		Assert.Empty(problem.Extensions);
	}

	[Fact]
	public void FailureWithErrors_IsValidationProblemDetails_WithItsErrors()
	{
		Result result = Result.Failure(HttpStatusCode.Conflict)
			.WithError("name", "taken")
			.WithError("name", "too short")
			.WithError("email", " ")
			.WithExtension("code", "N1");

		var problem = Assert.IsType<HttpValidationProblemDetails>(result.ToProblemDetails(Context()));

		Assert.Equal(["taken", "too short"], problem.Errors["name"]);
		Assert.False(problem.Errors.ContainsKey("email"));
		Assert.Equal("N1", problem.Extensions["code"]);
		Assert.Equal("Conflict", problem.Title);
		Assert.Equal(409, problem.Status);
	}

	[Fact]
	public void FailureWithBlankErrorsOnly_IsPlainProblemDetails()
	{
		ProblemDetails problem = Result.Failure(HttpStatusCode.Conflict).WithError("name", " ").ToProblemDetails(Context());

		Assert.IsType<ProblemDetails>(problem);
	}

	[Fact]
	public void FailureWithExtensionsOnly_IsPlainProblemDetails_WithThem()
	{
		ProblemDetails problem = Result.Failure(HttpStatusCode.Conflict)
			.WithExtension("code", "N1")
			.WithExtension("codes", "A")
			.WithExtension("codes", "B")
			.ToProblemDetails(Context());

		Assert.IsType<ProblemDetails>(problem);
		Assert.Equal("N1", problem.Extensions["code"]);
		Assert.Equal("A B", problem.Extensions["codes"]);
	}

	[Fact]
	public void StatusOutsideTheCachedRange_HasItsTypeUri()
	{
		ProblemDetails problem = Result.Failure((HttpStatusCode)600).ToProblemDetails(Context());

		Assert.Equal("https://httpstatuses.io/600", problem.Type);
	}

	[Fact]
	public void ServerFailureWithErrors_IsPlainProblemDetails()
	{
		ProblemDetails problem = Result.Failure(HttpStatusCode.InternalServerError).WithError("db", "down").ToProblemDetails(Context());

		Assert.IsType<ProblemDetails>(problem);
	}

	[Fact]
	public void Development_ExceptionIsAnError()
	{
		var exception = new InvalidOperationException("boom");

		var problem = Assert.IsType<HttpValidationProblemDetails>(
			Result.Failure(HttpStatusCode.NotFound).WithException(exception).ToProblemDetails(Context(Environments.Development)));
		ProblemDetails production = Result.Failure(HttpStatusCode.NotFound).WithException(exception).ToProblemDetails(Context());

		Assert.Equal(exception.ToString(), Assert.Single(problem.Errors["exception"]));
		Assert.IsType<ProblemDetails>(production);
	}

	[Fact]
	public void MvcValidationType_IsFilledDirectly()
	{
		Result result = Result.Failure().WithError("name", "required").WithExtension("code", "N1");

		ValidationProblemDetails problem = Assert.IsType<ValidationProblemDetails>(
			result.ToProblemDetails<ValidationProblemDetails>(Context()));
		ProblemDetails plain = Result.Failure(HttpStatusCode.NotFound).ToProblemDetails<ValidationProblemDetails>(Context());

		Assert.Equal(["required"], problem.Errors["name"]);
		Assert.Equal("N1", problem.Extensions["code"]);
		Assert.Equal(400, problem.Status);
		Assert.IsType<ProblemDetails>(plain);
	}

	[Fact]
	public void NotFound_CostsTheProblemDetails()
	{
		DefaultHttpContext context = Context();
		Result result = Result.Failure(HttpStatusCode.NotFound).WithTitle("Nope");

		Assert.InRange(LeastCost(() => result.ToProblemDetails(context)), 1, 200);
	}

	[Fact]
	public void Invalid_CostsTheProblemDetailsAndTheErrors()
	{
		DefaultHttpContext context = Context();
		Result result = Result.Failure().WithError("Name", "required").WithError("Email", "not an email");

		Assert.InRange(LeastCost(() => result.ToProblemDetails(context)), 1, 700);
	}

	private static long LeastCost(Func<ProblemDetails> build)
	{
		long least = long.MaxValue;
		for (int round = 0; round < 5; round++)
		{
			long before = GC.GetAllocatedBytesForCurrentThread();
			_ = build();
			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
		}

		return least;
	}

	private sealed class Environment : IWebHostEnvironment
	{
		public string EnvironmentName { get; set; } = Environments.Production;
		public string ApplicationName { get; set; } = "Test";
		public string WebRootPath { get; set; } = ".";
		public IFileProvider WebRootFileProvider { get; set; } = null!;
		public string ContentRootPath { get; set; } = ".";
		public IFileProvider ContentRootFileProvider { get; set; } = null!;
	}
}
