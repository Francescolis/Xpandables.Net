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
		Assert.Contains("\"$\":[\"Start must precede End.\"]", body, StringComparison.Ordinal);
	}

	[Fact] // archive e118430e
	public void ValidationResultWithoutMembers_IsKeptInTheErrors()
	{
		Result result = new[] { new ValidationResult("Start must precede End.") }.ToResult();

		System.Collections.ElementEntry entry = Assert.Single(result.Errors);
		Assert.Equal(System.Collections.ValidationResultExtensions.ObjectLevelKey, entry.Key);
		Assert.Equal("Start must precede End.", entry.Values.ToString());
	}

	[Theory] // A2: the first failure's status was kept, so an attribute 400 hid a validator's 403/404
	[InlineData(HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.NotFound, StatusCodes.Status404NotFound)]
	[InlineData(HttpStatusCode.BadRequest, HttpStatusCode.NotFound, HttpStatusCode.Conflict, StatusCodes.Status404NotFound)]
	[InlineData(HttpStatusCode.Conflict, HttpStatusCode.NotFound, HttpStatusCode.BadRequest, StatusCodes.Status409Conflict)]
	[InlineData(HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, StatusCodes.Status400BadRequest)]
	public async Task Validator_SeveralFailures_TheFirstSpecificStatusWins(
		HttpStatusCode first, HttpStatusCode second, HttpStatusCode third, int expected)
	{
		HttpContext context = CreateContext();
		ResultEndpointValidator sut = new(new SequenceValidatorProvider(
			[.. new[] { first, second, third }.Select(status =>
				(IValidator)new ThrowingValidator(new ResultException(Result.Failure(status).WithDetail(status.ToString()))))]));

		object? outcome = await sut.ValidateAsync(
			new DefaultEndpointFilterInvocationContext(context, new ValidatedArgument(), new ValidatedArgument(), new ValidatedArgument()),
			_ => ValueTask.FromResult<object?>("endpoint"));

		_ = await ExecuteAsync(outcome, context);
		Assert.Equal(expected, context.Response.StatusCode);
	}

	[Theory] // final review: the status came from one failure and the title from another (a 403 titled as a bad request)
	[InlineData(true)]
	[InlineData(false)]
	public async Task Validator_SeveralFailures_TheTitleFollowsTheStatus(bool attributeFirst)
	{
		HttpContext context = CreateContext();
		IValidator attribute = new FixedValidator([new ValidationResult("Name is required.", ["Name"])]);
		IValidator forbidden = new ThrowingValidator(new ResultException(Result.Failure(HttpStatusCode.Forbidden)));
		ResultEndpointValidator sut = new(new SequenceValidatorProvider(attributeFirst ? [attribute, forbidden] : [forbidden, attribute]));

		object? outcome = await sut.ValidateAsync(
			new DefaultEndpointFilterInvocationContext(context, new ValidatedArgument(), new ValidatedArgument()),
			_ => ValueTask.FromResult<object?>("endpoint"));

		string body = await ExecuteAsync(outcome, context);
		Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
		Assert.Contains($"\"title\":\"{HttpStatusCode.Forbidden.Title}\"", body, StringComparison.Ordinal);
		Assert.DoesNotContain("validation errors", body, StringComparison.Ordinal);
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
		// The registration it names is the one the provider finds by type (a bare IValidator<T> registration is not).
		Assert.Contains($"services.AddXValidator<{nameof(ValidatedArgument)}, {nameof(ValidatedArgument)}Validator>()", exception.Message, StringComparison.Ordinal);
	}

	// ---------------------------------------------------------------- content type

	[Fact]
	public async Task HeaderWriter_SuccessWithAValue_UsesTheContentTypeDeclaredForTheStatus()
	{
		HttpContext context = CreateContext(withDocumentedEndpoint: true);

		await new ResultHeaderWriter().WriteAsync(context, Result.Success(42));

		Assert.Equal("application/json", context.Response.ContentType);
	}

	[Fact]
	public async Task HeaderWriter_StringValue_IsLabelledAsText()
	{
		// A string returned by an endpoint is written as is (the Request Delegate Generator sets no content type for it):
		// labelling it with the declared JSON content type sent "hello ada" as application/json, which no JSON reader
		// accepts.
		HttpContext context = CreateContext(withDocumentedEndpoint: true);

		await new ResultHeaderWriter().WriteAsync(context, Result.Success("value"));

		Assert.Equal("text/plain; charset=utf-8", context.Response.ContentType);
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

		await new ResultHeaderWriter().WriteAsync(context, Result.Success(42, HttpStatusCode.Accepted));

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
		Assert.True(transaction.Disposed);
	}

	[Fact] // Review Focus 3: a failed commit surfaces its own exception
	public async Task UnitOfWork_CommitFailure_SurfacesTheCommitException()
	{
		TrackingTransaction transaction = new() { CommitException = new InvalidOperationException("commit failed") };
		DataUnitOfWorkBehavior<UnitOfWorkRequest, Result> behavior = new(new TrackingUnitOfWork(transaction));

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
			behavior.HandleAsync(new UnitOfWorkRequest(), () => ValueTask.FromResult(Result.Success()), CancellationToken.None).AsTask());

		Assert.Equal("commit failed", exception.Message);
		Assert.True(transaction.Disposed);
	}

	[Fact]
	public async Task UnitOfWork_SuccessfulResult_IsCommitted()
	{
		TrackingTransaction transaction = new();
		DataUnitOfWorkBehavior<UnitOfWorkRequest, Result> behavior = new(new TrackingUnitOfWork(transaction));

		await behavior.HandleAsync(new UnitOfWorkRequest(), () => ValueTask.FromResult(Result.Success()), CancellationToken.None);

		Assert.True(transaction.Committed);
	}

	// ---------------------------------------------------------------- routes

	// ---------------------------------------------------------------- result middleware

	[Fact] // A2: without AddXResultProblemDetails nor a host environment, the middleware resolved nothing or threw on the error path
	public async Task ResultMiddleware_WithoutAHostEnvironmentOrProblemDetailsService_WritesTheProblem()
	{
		DefaultHttpContext context = new() { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
		context.Response.Body = new MemoryStream();
		ResultMiddleware sut = ActivatorUtilities.CreateInstance<ResultMiddleware>(context.RequestServices);

		await sut.InvokeAsync(context, _ => throw new ResultException(Result.Failure(HttpStatusCode.NotFound)));

		string body = await ReadBodyAsync(context);
		Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
		Assert.Contains("\"status\":404", body, StringComparison.Ordinal);
	}

	[Fact] // A2
	public async Task ResultEndpointFilter_WithoutAProblemDetailsService_WritesTheFailure()
	{
		DefaultHttpContext context = new()
		{
			RequestServices = new ServiceCollection()
				.AddLogging()
				.AddSingleton<IWebHostEnvironment>(new TestEnvironment("Production"))
				.BuildServiceProvider()
		};
		context.Response.Body = new MemoryStream();
		ResultEndpointFilter sut = ActivatorUtilities.CreateInstance<ResultEndpointFilter>(context.RequestServices);

		_ = await sut.InvokeAsync(
			new DefaultEndpointFilterInvocationContext(context),
			_ => ValueTask.FromResult<object?>(Result.Failure(HttpStatusCode.Conflict)));

		Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
	}

	[Fact] // A2: a request the client aborted is not answered
	public async Task ResultMiddleware_RequestAborted_RethrowsWithoutAnswering()
	{
		HttpContext context = CreateContext();
		context.RequestAborted = new CancellationToken(canceled: true);

		await Assert.ThrowsAsync<OperationCanceledException>(() =>
			CreateMiddleware(context).InvokeAsync(context, _ => throw new OperationCanceledException()));

		Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
	}

	[Theory] // A2: every OperationCanceledException was rethrown, even one the request did not cause
	[InlineData(false, StatusCodes.Status500InternalServerError)]
	[InlineData(true, StatusCodes.Status504GatewayTimeout)]
	public async Task ResultMiddleware_CancellationNotCausedByTheRequest_IsAnswered(bool timeout, int expected)
	{
		HttpContext context = CreateContext();
		Exception exception = timeout
			? new TaskCanceledException("timed out", new TimeoutException())
			: new OperationCanceledException();

		await CreateMiddleware(context).InvokeAsync(context, _ => throw exception);

		Assert.Equal(expected, context.Response.StatusCode);
	}

	[Fact] // final review: a client reset surfaces as IOException; it was logged as unhandled and answered on a dead connection
	public async Task ResultMiddleware_RequestAbortedWithAnIOException_RethrowsWithoutAnswering()
	{
		HttpContext context = CreateContext();
		context.RequestAborted = new CancellationToken(canceled: true);

		await Assert.ThrowsAsync<IOException>(() =>
			CreateMiddleware(context).InvokeAsync(context, _ => throw new IOException("connection reset")));

		Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
	}

	[Fact] // final review: the status texts of an exception failure ignored the registered IHttpStatusCodeExtension
	public async Task ResultMiddleware_UsesTheRegisteredStatusTexts()
	{
		HttpContext context = CreateContext(configure: services => services.AddSingleton<IHttpStatusCodeExtension>(new LocalizedStatusTexts()));

		await CreateMiddleware(context).InvokeAsync(context, _ => throw new ResultException(Result.Failure(HttpStatusCode.NotFound)));

		string body = await ReadBodyAsync(context);
		Assert.Contains("\"title\":\"Introuvable\"", body, StringComparison.Ordinal);
		Assert.Contains("\"detail\":\"Ressource introuvable\"", body, StringComparison.Ordinal);
	}

	[Theory] // the registered status texts were skipped by a validation failure: its title and detail stayed in English
	[InlineData(false)]
	[InlineData(true)]
	public async Task Validator_ValidationFailure_UsesTheRegisteredStatusTexts(bool thrown)
	{
		HttpContext context = CreateContext(configure: services => services.AddSingleton<IHttpStatusCodeExtension>(new FrenchStatusTexts()));
		var failure = new ValidationResult("Le nom est requis.", ["Name"]);
		IValidator validator = thrown ? new ThrowingValidator(new ValidationException(failure, null, null)) : new FixedValidator([failure]);
		ResultEndpointValidator sut = new(new SingleValidatorProvider(validator));

		object? outcome = await sut.ValidateAsync(
			new DefaultEndpointFilterInvocationContext(context, new ValidatedArgument()),
			_ => ValueTask.FromResult<object?>("endpoint"));

		string body = await ExecuteAsync(outcome, context);
		Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
		Assert.Contains("\"title\":\"Requête invalide\"", body, StringComparison.Ordinal);
		Assert.Contains("\"detail\":\"Détail 400\"", body, StringComparison.Ordinal);
		Assert.Contains("Le nom est requis.", body, StringComparison.Ordinal);
	}

	[Theory] // a ResultException or a ValidationException thrown by the endpoint: the registered status texts
	[InlineData(false)]
	[InlineData(true)]
	public async Task ResultMiddleware_ThrownFailureWithErrors_UsesTheRegisteredStatusTexts(bool validation)
	{
		HttpContext context = CreateContext(configure: services => services.AddSingleton<IHttpStatusCodeExtension>(new FrenchStatusTexts()));
		Exception exception = validation
			? new ValidationException(new ValidationResult("Le nom est requis.", ["Name"]), null, null)
			: new ResultException(Result.Failure(HttpStatusCode.Conflict).WithError("name", "Déjà pris."));

		await CreateMiddleware(context).InvokeAsync(context, _ => throw exception);

		string body = await ReadBodyAsync(context);
		string status = validation ? "400" : "409";
		Assert.Contains($"\"detail\":\"Détail {status}\"", body, StringComparison.Ordinal);
		Assert.Contains(validation ? "\"title\":\"Requête invalide\"" : "\"title\":\"Conflit\"", body, StringComparison.Ordinal);
	}

	[Fact] // A2: pins the System.Net 10.1.0 mapping through the middleware
	public async Task ResultMiddleware_UnauthorizedAccess_IsForbidden()
	{
		HttpContext context = CreateContext();

		await CreateMiddleware(context).InvokeAsync(context, _ => throw new UnauthorizedAccessException("not yours"));

		Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
	}

	[Theory] // A2: the framework's binding message was echoed to every client
	[InlineData("Production", false)]
	[InlineData("Development", true)]
	public async Task ResultMiddleware_BadHttpRequest_EchoesTheFrameworkMessageOnlyInDevelopment(string environment, bool echoed)
	{
		HttpContext context = CreateContext(environment: environment);

		await CreateMiddleware(context).InvokeAsync(context, _ =>
			throw new BadHttpRequestException("Failed to read parameter \"Order order\" from the request body as JSON."));

		string body = await ReadBodyAsync(context);
		Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
		// Keyed by the parameter name, as validation errors are by member (final review: the key carried the CLR type).
		Assert.Contains("\"order\":[", body, StringComparison.Ordinal);
		Assert.Equal(echoed, body.Contains("Failed to read", StringComparison.Ordinal));
		Assert.Equal(echoed, body.Contains("Order order", StringComparison.Ordinal));
	}

	[Fact]
	public async Task ResultMiddleware_WithoutAHeaderWriter_StillWritesTheProblem()
	{
		HttpContext context = CreateContext();

		await CreateMiddleware(context).InvokeAsync(context, _ => throw new ResultException(Result.Failure(HttpStatusCode.NotFound)));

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

		await CreateMiddleware(context).InvokeAsync(context, _ => throw new ResultException(Result.Failure(HttpStatusCode.NotFound)));

		Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
	}

	[Fact]
	public async Task ResultMiddleware_WithoutReflectionJsonMetadata_WritesTheProblem()
	{
		// As in a trimmed or native AOT application: problem details are serialized with the framework's
		// source-generated metadata only, which knows ProblemDetails and HttpValidationProblemDetails but not
		// MVC's ValidationProblemDetails.
		HttpContext context = CreateContext(configure: WithoutReflectionJsonMetadata);

		await CreateMiddleware(context).InvokeAsync(context, _ => throw new ResultException(Result.Failure(HttpStatusCode.NotFound)));

		string body = await ReadBodyAsync(context);
		Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
		Assert.StartsWith("application/problem+json", context.Response.ContentType, StringComparison.Ordinal);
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
		Assert.Contains("\"name\":[\"Name is required.\"]", body, StringComparison.Ordinal);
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

	[Fact] // final review: the validator factory was a singleton holding the root provider
	public void AddXResultEndpointValidator_ResolvesValidatorsFromTheRequestScope()
	{
		ServiceCollection services = new();
		services.AddScoped<ScopedDependency>();
		services.AddXResultEndpointValidator().AddXValidator<ValidatedArgument, ScopedArgumentValidator>();
		using ServiceProvider root = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
		using IServiceScope first = root.CreateScope();
		using IServiceScope second = root.CreateScope();

		var a = (ScopedArgumentValidator?)first.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(ValidatedArgument));
		var b = (ScopedArgumentValidator?)second.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(ValidatedArgument));

		Assert.NotNull(a);
		Assert.NotNull(b);
		Assert.NotSame(a.Dependency, b.Dependency);
	}

	[Fact]
	public async Task Validator_GenericArgumentWithoutAValidator_NamesItInCSharp()
	{
		HttpContext context = CreateContext();
		ResultEndpointValidator sut = new(new NoValidatorProvider());

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
			await sut.ValidateAsync(
				new DefaultEndpointFilterInvocationContext(context, new GenericArgument<int>()),
				_ => ValueTask.FromResult<object?>("endpoint")));

		Assert.Contains("services.AddXValidator<GenericArgument<Int32>, GenericArgumentValidator>()", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void AddXAuthorizationPolicyEvaluator_WithoutAddAuthorization_ResolvesTheEvaluator()
	{
		ServiceCollection services = new();
		services.AddLogging().AddXAuthorizationPolicyEvaluator();
		using ServiceProvider provider = services.BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();

		Assert.IsType<AuthorizationServicePolicyEvaluator>(scope.ServiceProvider.GetRequiredService<IPipelinePolicyEvaluator>());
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

	public sealed record ValidatedArgument : IRequiresValidation;

	public sealed record GenericArgument<T> : IRequiresValidation;

	internal sealed class ScopedDependency;

	internal sealed class ScopedArgumentValidator(ScopedDependency dependency) : Validator<ValidatedArgument>
	{
		public ScopedDependency Dependency => dependency;

		public override IReadOnlyCollection<ValidationResult> Validate(ValidatedArgument instance) => [];
	}

	internal sealed class SingleValidatorProvider(IValidator validator) : IValidatorProvider
	{
		public IValidator? TryGetValidator(Type type) => validator;

		public IValidator? TryGetValidator<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.AllProperties)] TArgument>()
			where TArgument : class, IRequiresValidation => validator;
	}

	/// <summary>One validator per argument, in order.</summary>
	internal sealed class SequenceValidatorProvider(IValidator[] validators) : IValidatorProvider
	{
		private int _next;

		public IValidator? TryGetValidator(Type type) => validators[_next++];

		public IValidator? TryGetValidator<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.AllProperties)] TArgument>()
			where TArgument : class, IRequiresValidation => validators[_next++];
	}

	internal sealed class NoValidatorProvider : IValidatorProvider
	{
		public IValidator? TryGetValidator(Type type) => null;

		public IValidator? TryGetValidator<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.AllProperties)] TArgument>()
			where TArgument : class, IRequiresValidation => null;
	}

	internal sealed class NullValidatorProvider : IValidatorProvider
	{
		public IValidator? TryGetValidator(Type type) => null;

		public IValidator? TryGetValidator<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.AllProperties)] TArgument>()
			where TArgument : class, IRequiresValidation => null;
	}

	internal sealed class FixedValidator(IReadOnlyCollection<ValidationResult> results) : IValidator
	{
		public int Order => 0;

		public IReadOnlyCollection<ValidationResult> Validate(object instance) => results;
	}

	internal sealed class ThrowingValidator(Exception exception) : IValidator
	{
		public int Order => 0;

		public IReadOnlyCollection<ValidationResult> Validate(object instance) => throw exception;
	}

	internal sealed class LocalizedStatusTexts : HttpStatusCodeExtension
	{
		public override string GetTitle(HttpStatusCode httpStatusCode) => httpStatusCode == HttpStatusCode.NotFound ? "Introuvable" : base.GetTitle(httpStatusCode);

		public override string GetDetail(HttpStatusCode httpStatusCode) => httpStatusCode == HttpStatusCode.NotFound ? "Ressource introuvable" : base.GetDetail(httpStatusCode);
	}

	internal sealed class FrenchStatusTexts : HttpStatusCodeExtension
	{
		public override string GetTitle(HttpStatusCode httpStatusCode) => httpStatusCode switch
		{
			HttpStatusCode.BadRequest => "Requête invalide",
			HttpStatusCode.Conflict => "Conflit",
			_ => base.GetTitle(httpStatusCode),
		};

		public override string GetDetail(HttpStatusCode httpStatusCode) => $"Détail {(int)httpStatusCode}";
	}

	internal sealed class CustomHeaderWriter : IResultHeaderWriter
	{
		public Task WriteAsync(HttpContext context, Result result) => Task.CompletedTask;
	}

	internal sealed class TestEnvironment(string name) : IWebHostEnvironment
	{
		public string WebRootPath { get; set; } = string.Empty;
		public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
		public string ApplicationName { get; set; } = "tests";
		public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
		public string ContentRootPath { get; set; } = string.Empty;
		public string EnvironmentName { get; set; } = name;
	}

	public sealed record UnitOfWorkRequest : IRequest<Result>, IRequiresDataUnitOfWork;

	internal sealed class TrackingUnitOfWork(TrackingTransaction transaction) : IDataUnitOfWork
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

	internal sealed class TrackingTransaction : IDataTransaction
	{
		private readonly List<Action> _onCommitted = [];

		public bool Committed { get; private set; }
		public bool RolledBack { get; private set; }
		public bool Disposed { get; private set; }
		public Exception? CommitException { get; init; }
		public System.Data.Common.DbTransaction DbTransaction => throw new NotSupportedException();
		public IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;
		public bool IsCompleted => Committed || RolledBack;
		public bool IsCommitted => Committed;
		public bool IsRolledBack => RolledBack;

		public void OnCommitted(Action callback) => _onCommitted.Add(callback);
		public void OnCommitted(Func<CancellationToken, ValueTask> callback) => _onCommitted.Add(() => callback(CancellationToken.None).AsTask().GetAwaiter().GetResult());

		public Task CommitAsync(CancellationToken cancellationToken = default)
		{
			if (CommitException is not null)
			{
				return Task.FromException(CommitException);
			}

			Committed = true;
			_onCommitted.ForEach(static callback => callback());
			return Task.CompletedTask;
		}

		public void Commit()
		{
			Committed = true;
			_onCommitted.ForEach(static callback => callback());
		}

		public Task RollbackAsync(CancellationToken cancellationToken = default)
		{
			RolledBack = true;
			return Task.CompletedTask;
		}

		public void Rollback() => RolledBack = true;

		public void Dispose() => Disposed = true;

		public ValueTask DisposeAsync()
		{
			Disposed = true;
			return ValueTask.CompletedTask;
		}
	}
}

/// <summary>The metadata ASP.NET Core's own problem details context provides: no MVC types.</summary>
[System.Text.Json.Serialization.JsonSerializable(typeof(ProblemDetails))]
[System.Text.Json.Serialization.JsonSerializable(typeof(HttpValidationProblemDetails))]
[System.Text.Json.Serialization.JsonSourceGenerationOptions(System.Text.Json.JsonSerializerDefaults.Web)]
internal sealed partial class FrameworkProblemDetailsJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
