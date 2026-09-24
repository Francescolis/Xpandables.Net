namespace AspNetCore.Net.Tests;

using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Handlers;
using System.Net;
using System.Results;
using System.Text;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Defects of the ASP.NET Core integration fixed in 10.1.0.
/// </summary>
public sealed class AspNetCoreCorrectnessTests
{
	// ---------------------------------------------------------------- validation

	[Fact]
	public async Task Validator_FailureWithoutMemberErrors_StopsTheEndpoint()
	{
		(object? outcome, bool endpointRan, HttpContext context) = await ValidateAsync(
			new FixedValidator([new ValidationResult("Start must precede End.")]));

		Assert.False(endpointRan);
		string body = await ExecuteAsync(outcome, context);
		Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
		Assert.Contains("Start must precede End.", body, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Validator_ResultExceptionWithAStatus_KeepsTheStatus()
	{
		(object? outcome, bool endpointRan, HttpContext context) = await ValidateAsync(
			new ThrowingValidator(new ResultException(Result.Failure(HttpStatusCode.Conflict).WithDetail("Already exists."))));

		Assert.False(endpointRan);
		await ExecuteAsync(outcome, context);
		Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
	}

	[Fact]
	public async Task Validator_Failure_IsRenderedWhateverTheFilterOrder()
	{
		(object? outcome, _, HttpContext context) = await ValidateAsync(
			new FixedValidator([new ValidationResult("Name is required.", ["Name"])]));

		// Outermost, the validation filter's result is not seen by the result filter: it must be a response
		// on its own, not a Result the endpoint pipeline would serialize with 200.
		Assert.IsAssignableFrom<IResult>(outcome);
		Assert.IsNotType<Result>(outcome, exactMatch: false);
		await ExecuteAsync(outcome, context);
		Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
		Assert.StartsWith("application/problem+json", context.Response.ContentType, StringComparison.Ordinal);
	}

	[Fact]
	public void ValidationResultWithoutMembers_IsKeptInTheErrors()
	{
		Result result = new[] { new ValidationResult("Start must precede End.") }.ToResult();

		System.Collections.ElementEntry entry = Assert.Single(result.Errors);
		Assert.Equal(System.Collections.ValidationResultExtensions.ObjectLevelKey, entry.Key);
		Assert.Equal("Start must precede End.", entry.Values.ToString());
	}

	[Fact]
	public async Task Validator_ArgumentWithoutAValidator_FailsLoudly()
	{
		HttpContext context = CreateContext();
		bool endpointRan = false;
		ResultEndpointValidator sut = new(new NoValidatorProvider());

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await sut.ValidateAsync(
				new DefaultEndpointFilterInvocationContext(context, new ValidatedArgument()),
				_ =>
				{
					endpointRan = true;
					return ValueTask.FromResult<object?>("endpoint");
				}));

		Assert.False(endpointRan);
		Assert.Contains(nameof(ValidatedArgument), exception.Message, StringComparison.Ordinal);
	}

	// ---------------------------------------------------------------- content type

	[Fact]
	public async Task HeaderWriter_SuccessWithAValue_UsesTheContentTypeDeclaredForTheStatus()
	{
		HttpContext context = CreateContext(withDocumentedEndpoint: true);

		await new ResultHeaderWriter().WriteAsync(context, Result.Success("value"));

		Assert.Equal("application/json", context.Response.ContentType);
	}

	[Fact]
	public async Task HeaderWriter_SuccessWithoutBody_SetsNoContentType()
	{
		HttpContext context = CreateContext(withDocumentedEndpoint: true);

		await new ResultHeaderWriter().WriteAsync(context, Result.Success());

		Assert.Null(context.Response.ContentType);
	}

	[Fact]
	public async Task HeaderWriter_UndeclaredStatus_SetsNoContentType()
	{
		HttpContext context = CreateContext(withDocumentedEndpoint: true);

		await new ResultHeaderWriter().WriteAsync(context, Result.Success("value", HttpStatusCode.Accepted));

		Assert.Null(context.Response.ContentType);
	}

	// ---------------------------------------------------------------- unit of work

	[Fact]
	public async Task UnitOfWork_FailedResult_IsRolledBack()
	{
		TrackingTransaction transaction = new();
		DataUnitOfWorkBehavior<UnitOfWorkRequest, Result> behavior = new(new TrackingUnitOfWork(transaction));

		Result response = await behavior.HandleAsync(
			new UnitOfWorkRequest(),
			() => ValueTask.FromResult(Result.Failure(HttpStatusCode.Conflict)),
			CancellationToken.None);

		Assert.False(response.IsSuccess);
		Assert.False(transaction.Committed);
		Assert.True(transaction.RolledBack);
	}

	[Fact]
	public async Task UnitOfWork_SuccessfulResult_IsCommitted()
	{
		TrackingTransaction transaction = new();
		DataUnitOfWorkBehavior<UnitOfWorkRequest, Result> behavior = new(new TrackingUnitOfWork(transaction));

		await behavior.HandleAsync(new UnitOfWorkRequest(), () => ValueTask.FromResult(Result.Success()), CancellationToken.None);

		Assert.True(transaction.Committed);
	}

	[Fact]
	public async Task UnitOfWork_InsideAnActiveTransaction_JoinsIt()
	{
		TrackingTransaction outer = new();
		TrackingUnitOfWork unitOfWork = new(outer);
		await unitOfWork.BeginTransactionAsync();
		DataUnitOfWorkBehavior<UnitOfWorkRequest, Result> behavior = new(unitOfWork);

		await behavior.HandleAsync(new UnitOfWorkRequest(), () => ValueTask.FromResult(Result.Success()), CancellationToken.None);

		Assert.Equal(1, unitOfWork.BeginCount);
		Assert.False(outer.Committed, "The nested request committed the outer transaction.");
	}

	[Fact]
	public void BehaviorRegistrations_AreAvailable()
	{
		ServiceCollection services = new();

		services.AddXDataUnitOfWorkBehavior().AddXValidationBehavior();
		services.AddXDataUnitOfWorkBehavior().AddXValidationBehavior();

		Assert.Single(services, d => d.ServiceType == typeof(IPipelineBehavior<,>) && d.ImplementationType == typeof(DataUnitOfWorkBehavior<,>));
		Assert.Single(services, d => d.ServiceType == typeof(IPipelineBehavior<,>) && d.ImplementationType == typeof(ValidationBehavior<,>));
	}

	// ---------------------------------------------------------------- routes

	[Fact]
	public void AddXMinimalEndpointRoutes_CallsTheRoutesAddServices()
	{
		ServiceCollection services = new();

		services.AddXMinimalEndpointRoutes(typeof(ServiceRegisteringRoute).Assembly);

		Assert.Contains(services, d => d.ServiceType == typeof(RouteRegisteredService));
	}

	[Fact]
	public void AddXMinimalEndpointRoutes_WithConfiguration_PassesIt()
	{
		ServiceCollection services = new();
		IConfiguration configuration = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?> { ["Route:Name"] = "configured" })
			.Build();

		services.AddXMinimalEndpointRoutes(configuration, typeof(ServiceRegisteringRoute).Assembly);

		ServiceDescriptor descriptor = Assert.Single(services, d => d.ServiceType == typeof(RouteConfiguredValue));
		Assert.Equal("configured", ((RouteConfiguredValue)descriptor.ImplementationInstance!).Value);
	}

	[Fact]
	public void UseXMinimalEndpointRoutes_CallsTheRoutesUseServices()
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
		builder.Services.AddTransient<IMinimalEndpointRoute, ServiceRegisteringRoute>();
		using WebApplication app = builder.Build();
		ServiceRegisteringRoute.UseServicesCalls = 0;

		app.UseXMinimalEndpointRoutes();

		Assert.Equal(1, ServiceRegisteringRoute.UseServicesCalls);
	}

	// ---------------------------------------------------------------- result middleware

	[Fact]
	public async Task ResultMiddleware_WithoutAHeaderWriter_StillWritesTheProblem()
	{
		HttpContext context = CreateContext();

		await CreateMiddleware(context).InvokeAsync(context, _ => throw new KeyNotFoundException("no order 42"));

		Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
	}

	[Fact]
	public async Task ResultMiddleware_InProduction_DoesNotSendTheExceptionMessage()
	{
		HttpContext context = CreateContext(environment: "Production");

		await CreateMiddleware(context).InvokeAsync(context, _ => throw new InvalidOperationException("connection string Password=hunter2"));

		string body = await ReadBodyAsync(context);
		Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
		Assert.DoesNotContain("hunter2", body, StringComparison.Ordinal);
	}

	[Fact]
	public async Task ResultMiddleware_ClientAcceptingOnlyHtml_DoesNotThrow()
	{
		HttpContext context = CreateContext();
		context.Request.Headers.Accept = "text/html";

		await CreateMiddleware(context).InvokeAsync(context, _ => throw new KeyNotFoundException("missing"));

		Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
	}

	[Fact]
	public async Task ResultMiddleware_WithoutReflectionJsonMetadata_WritesTheProblem()
	{
		// As in a trimmed or native AOT application: problem details are serialized with the framework's
		// source-generated metadata only, which knows ProblemDetails and HttpValidationProblemDetails but not
		// MVC's ValidationProblemDetails.
		HttpContext context = CreateContext(configure: WithoutReflectionJsonMetadata);

		await CreateMiddleware(context).InvokeAsync(context, _ => throw new KeyNotFoundException("no order 42"));

		string body = await ReadBodyAsync(context);
		Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
		Assert.Contains("\"status\":404", body, StringComparison.Ordinal);
	}

	[Fact]
	public async Task Validator_WithoutReflectionJsonMetadata_WritesTheErrors()
	{
		HttpContext context = CreateContext(configure: WithoutReflectionJsonMetadata);
		ResultEndpointValidator sut = new(new SingleValidatorProvider(new FixedValidator([new ValidationResult("Name is required.", ["Name"])])));

		object? outcome = await sut.ValidateAsync(
			new DefaultEndpointFilterInvocationContext(context, new ValidatedArgument()),
			_ => ValueTask.FromResult<object?>("endpoint"));

		string body = await ExecuteAsync(outcome, context);
		Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
		Assert.Contains("\"Name\":[\"Name is required.\"]", body, StringComparison.Ordinal);
	}

	[Fact]
	public void ToProblemDetails_ForAValidationStatus_IsTheFrameworkValidationType()
	{
		HttpContext context = CreateContext();

		ProblemDetails problem = Result.Failure(HttpStatusCode.BadRequest)
			.WithError("Name", "Name is required.")
			.ToProblemDetails(context);

		HttpValidationProblemDetails validation = Assert.IsType<HttpValidationProblemDetails>(problem);
		Assert.Equal(["Name is required."], validation.Errors["Name"]);
	}

	// ---------------------------------------------------------------- registrations

	[Fact]
	public void AddXResultEndpointValidator_KeepsAHeaderWriterRegisteredEarlier()
	{
		ServiceCollection services = new();
		services.AddXResultHeaderWriter<CustomHeaderWriter>();

		services.AddXResultEndpointValidator();
		services.AddXResultHeaderWriter();

		ServiceDescriptor descriptor = Assert.Single(services, d => d.ServiceType == typeof(IResultHeaderWriter));
		Assert.Equal(typeof(CustomHeaderWriter), descriptor.ImplementationType);
	}

	[Fact]
	public void AddXResultEndpointValidator_KeepsAValidatorProviderRegisteredEarlier()
	{
		ServiceCollection services = new();
		services.AddScoped<IValidatorProvider, NullValidatorProvider>();

		services.AddXResultEndpointValidator();

		ServiceDescriptor descriptor = Assert.Single(services, d => d.ServiceType == typeof(IValidatorProvider));
		Assert.Equal(typeof(NullValidatorProvider), descriptor.ImplementationType);
	}

	// ---------------------------------------------------------------- MVC

	[Fact]
	public void ControllerResultMvcOptions_LeavesEndpointRoutingOn()
	{
		MvcOptions options = new();

		new ControllerResultMvcOptions().Configure(options);

		Assert.True(options.EnableEndpointRouting);
	}

	[Fact]
	public async Task ControllerResultFilter_Failure_IsAProblemDetails()
	{
		HttpContext context = CreateContext();
		ResultExecutingContext executing = CreateResultContext(context, Result.Failure(HttpStatusCode.NotFound).WithDetail("No order 42."));

		await new ControllerResultFilter().OnResultExecutionAsync(executing, () => Task.FromResult<ResultExecutedContext>(null!));

		ObjectResult objectResult = Assert.IsAssignableFrom<ObjectResult>(executing.Result);
		ProblemDetails problem = Assert.IsAssignableFrom<ProblemDetails>(objectResult.Value);
		Assert.Equal(StatusCodes.Status404NotFound, objectResult.StatusCode);
		Assert.Equal(StatusCodes.Status404NotFound, problem.Status);
	}

	[Fact]
	public async Task ControllerResultFilter_SuccessWithoutValue_SendsNoEnvelope()
	{
		HttpContext context = CreateContext();
		ResultExecutingContext executing = CreateResultContext(context, Result.Success(HttpStatusCode.NoContent));

		await new ControllerResultFilter().OnResultExecutionAsync(executing, () => Task.FromResult<ResultExecutedContext>(null!));

		Assert.IsNotType<ObjectResult>(executing.Result, exactMatch: false);
		Assert.Equal(StatusCodes.Status204NoContent, Assert.IsAssignableFrom<Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult>(executing.Result).StatusCode);
	}

	// ---------------------------------------------------------------- helpers

	/// <summary>
	/// Serializes problem details with source-generated metadata for the two types the framework's own context
	/// covers, as a trimmed or native AOT application does.
	/// </summary>
	private static void WithoutReflectionJsonMetadata(IServiceCollection services) =>
		services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(options =>
			options.SerializerOptions.TypeInfoResolver = FrameworkProblemDetailsJsonContext.Default);

		private static async Task<(object? Outcome, bool EndpointRan, HttpContext Context)> ValidateAsync(IValidator validator)
	{
		HttpContext context = CreateContext();
		bool endpointRan = false;
		ResultEndpointValidator sut = new(new SingleValidatorProvider(validator));

		object? outcome = await sut.ValidateAsync(
			new DefaultEndpointFilterInvocationContext(context, new ValidatedArgument()),
			_ =>
			{
				endpointRan = true;
				return ValueTask.FromResult<object?>("endpoint");
			});

		return (outcome, endpointRan, context);
	}

	private static async Task<string> ExecuteAsync(object? outcome, HttpContext context)
	{
		IResult result = Assert.IsAssignableFrom<IResult>(outcome);
		await result.ExecuteAsync(context);
		return await ReadBodyAsync(context);
	}

	private static async Task<string> ReadBodyAsync(HttpContext context)
	{
		context.Response.Body.Position = 0;
		using StreamReader reader = new(context.Response.Body, Encoding.UTF8, leaveOpen: true);
		return await reader.ReadToEndAsync();
	}

	private static ResultMiddleware CreateMiddleware(HttpContext context) =>
		new(NullLoggerFactory.Instance, context.RequestServices.GetRequiredService<IProblemDetailsService>());

	private static HttpContext CreateContext(
		bool withDocumentedEndpoint = false,
		string environment = "Production",
		Action<IServiceCollection>? configure = null)
	{
		ServiceCollection services = new();
		services.AddLogging();
		services.AddProblemDetails();
		services.AddSingleton<IWebHostEnvironment>(new TestEnvironment(environment));
		configure?.Invoke(services);

		DefaultHttpContext context = new()
		{
			RequestServices = services.BuildServiceProvider()
		};
		context.Response.Body = new MemoryStream();

		if (withDocumentedEndpoint)
		{
			// The README pattern: the success type first, the problem responses after it.
			context.SetEndpoint(new Endpoint(
				_ => Task.CompletedTask,
				new EndpointMetadataCollection(
					new ProducesResponseTypeMetadata(StatusCodes.Status200OK, typeof(string), ["application/json"]),
					new ProducesResponseTypeMetadata(StatusCodes.Status500InternalServerError, typeof(ProblemDetails), ["application/problem+json"])),
				"documented"));
		}

		return context;
	}

	private static ResultExecutingContext CreateResultContext(HttpContext context, Result result) =>
		new(
			new ActionContext(context, new RouteData(), new ActionDescriptor()),
			[],
			new ObjectResult(result),
			controller: new object());

	public sealed record ValidatedArgument : IRequiresValidation;

	private sealed class SingleValidatorProvider(IValidator validator) : IValidatorProvider
	{
		public IValidator? TryGetValidator(Type type) => validator;

		public IValidator? TryGetValidator<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.AllProperties)] TArgument>()
			where TArgument : class, IRequiresValidation => validator;
	}

	private sealed class NoValidatorProvider : IValidatorProvider
	{
		public IValidator? TryGetValidator(Type type) => null;

		public IValidator? TryGetValidator<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.AllProperties)] TArgument>()
			where TArgument : class, IRequiresValidation => null;
	}

	private sealed class NullValidatorProvider : IValidatorProvider
	{
		public IValidator? TryGetValidator(Type type) => null;

		public IValidator? TryGetValidator<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.AllProperties)] TArgument>()
			where TArgument : class, IRequiresValidation => null;
	}

	private sealed class FixedValidator(IReadOnlyCollection<ValidationResult> results) : IValidator
	{
		public int Order => 0;

		public IReadOnlyCollection<ValidationResult> Validate(object instance) => results;
	}

	private sealed class ThrowingValidator(Exception exception) : IValidator
	{
		public int Order => 0;

		public IReadOnlyCollection<ValidationResult> Validate(object instance) => throw exception;
	}

	private sealed class CustomHeaderWriter : IResultHeaderWriter
	{
		public Task WriteAsync(HttpContext context, Result result) => Task.CompletedTask;
	}

	private sealed class TestEnvironment(string name) : IWebHostEnvironment
	{
		public string WebRootPath { get; set; } = string.Empty;
		public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
		public string ApplicationName { get; set; } = "tests";
		public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
		public string ContentRootPath { get; set; } = string.Empty;
		public string EnvironmentName { get; set; } = name;
	}

	public sealed record UnitOfWorkRequest : IRequest<Result>, IRequiresDataUnitOfWork;

	private sealed class TrackingUnitOfWork(TrackingTransaction transaction) : IDataUnitOfWork
	{
		public int BeginCount { get; private set; }
		public IDataConnectionScope ConnectionScope => throw new NotSupportedException();
		public IDataTransaction? CurrentTransaction => BeginCount > 0 && !transaction.IsCompleted ? transaction : null;
		public bool HasActiveTransaction => CurrentTransaction is not null;

		public Task<IDataTransaction> BeginTransactionAsync(
			IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
			CancellationToken cancellationToken = default)
		{
			if (HasActiveTransaction)
			{
				throw new InvalidOperationException("A transaction is already active in this scope.");
			}

			BeginCount++;
			return Task.FromResult<IDataTransaction>(transaction);
		}

		public IDataTransaction BeginTransaction(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted) =>
			BeginTransactionAsync(isolationLevel).GetAwaiter().GetResult();

		public IDataRepository<TEntity> GetRepository<TEntity>() where TEntity : class => throw new NotSupportedException();

		public void Dispose() { }

		public ValueTask DisposeAsync() => ValueTask.CompletedTask;
	}

	private sealed class TrackingTransaction : IDataTransaction
	{
		public bool Committed { get; private set; }
		public bool RolledBack { get; private set; }
		public System.Data.Common.DbTransaction DbTransaction => throw new NotSupportedException();
		public IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;
		public bool IsCompleted => Committed || RolledBack;
		public bool IsCommitted => Committed;
		public bool IsRolledBack => RolledBack;

		public Task CommitAsync(CancellationToken cancellationToken = default)
		{
			Committed = true;
			return Task.CompletedTask;
		}

		public void Commit() => Committed = true;

		public Task RollbackAsync(CancellationToken cancellationToken = default)
		{
			RolledBack = true;
			return Task.CompletedTask;
		}

		public void Rollback() => RolledBack = true;

		public void Dispose() { }

		public ValueTask DisposeAsync() => ValueTask.CompletedTask;
	}
}

public sealed class RouteRegisteredService;

public sealed record RouteConfiguredValue(string? Value);

public sealed class ServiceRegisteringRoute : MinimalEndpointRoute
{
	public static int UseServicesCalls;

	public override void AddRoutes(IEndpointRouteBuilder app) { }

	public override void AddServices(IServiceCollection services) => services.AddSingleton<RouteRegisteredService>();

	public override void AddServices(IServiceCollection services, IConfiguration configuration)
	{
		AddServices(services);
		services.AddSingleton(new RouteConfiguredValue(configuration["Route:Name"]));
	}

	public override void UseServices(WebApplication application) => Interlocked.Increment(ref UseServicesCalls);
}

/// <summary>The metadata ASP.NET Core's own problem details context provides: no MVC types.</summary>
[System.Text.Json.Serialization.JsonSerializable(typeof(ProblemDetails))]
[System.Text.Json.Serialization.JsonSerializable(typeof(HttpValidationProblemDetails))]
[System.Text.Json.Serialization.JsonSourceGenerationOptions(System.Text.Json.JsonSerializerDefaults.Web)]
internal sealed partial class FrameworkProblemDetailsJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
