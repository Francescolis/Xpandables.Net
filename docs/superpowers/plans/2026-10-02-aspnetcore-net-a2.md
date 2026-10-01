# AspNetCore.Net A2 and AspNetCore.AsyncPaged Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix every remaining recorded defect of Xpandables.AspNetCore.Net (A2 backlog and pending rows), review Xpandables.AspNetCore.AsyncPaged, and leave both Native AOT clean and documented.

**Architecture:**
- One internal helper, `HttpResultContext`, holds what the middleware, the problem-details service and the result extensions share: the host environment, the status texts, and the exception → `Result` mapping.
- System.Net loses its environment-variable guess and keeps member-less validation errors under `$`.
- Each other fix is local to the type that owns it: the header writer, the validator merge, the event-context middleware, the OpenAPI convention and the paged result.

**Tech Stack:** .NET 10, C# latest, ASP.NET Core minimal APIs (Request Delegate Generator), xUnit 2.9.3, Docker (`mcr.microsoft.com/dotnet/sdk:10.0`).

**Spec:** `docs/superpowers/specs/2026-10-02-aspnetcore-net-a2-design.md`

## Global Constraints

- **AOT:** Native AOT by source generation. No reflection fallback, no feature switches.
- **Forbidden:** no `[Obsolete]`, no `UnconditionalSuppressMessage`, no `Justification = "<Pending>"`.
- **AspNetCore.Net sources must not contain** the tokens listed in `AspNetCore.Net.Tests/NoReflectionTests.cs` (`MakeGenericType`, `Activator.CreateInstance`, `RequiresUnreferencedCode`, …).
- **Breaking changes** are free (10.1.0 is unreleased). Document them in BREAKING-CHANGES.md, MIGRATION.md and CHANGELOG.md.
- **Owner rulings (spec):**
  - no `WWW-Authenticate` from the library;
  - development comes from `IWebHostEnvironment` only;
  - a correlation/causation identifier over 100 characters or not visible ASCII is rejected;
  - a cancellation the request did not cause is 504 (it wraps a `TimeoutException`) or 500 (otherwise);
  - a request the client aborted is rethrown without an answer.
- **Builds and tests:**
  - Tests run in the .NET SDK container (`$W/green.sh`).
  - Every library builds at 0 warnings (TreatWarningsAsErrors).
  - The AOT probe publishes with 0 `IL2xxx`/`IL3xxx`/`X…` warnings.
- **Commits** end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Nothing is pushed. The owner chooses the merge.
- **Final review:** every finding is fixed, minors included.

## Review Focus

1. **Custom problem details.** An application's exception handler supplies a problem details object with its own `Title` together with the exception. That object is kept as is, not replaced by the mapped one. (Task 2 test `TryWriteAsync_ProblemWithATitle_IsKept`.)
2. **Already-escaped relative `Location`.** A relative `Location` that is already percent-encoded, with a query (`/a%20b?x=1`), is written unchanged. It must not be encoded twice. (Task 4 test `WriteAsync_EscapedRelativeLocation_IsWrittenAsIs`.)
3. **Correlation boundary.** A correlation header of exactly 100 characters is kept; one of 101 is rejected. (Task 5 theory `CorrelationHeader_LongerThanTheEventColumns_IsRejected`.)
4. **Mixed validation statuses.** Several validators fail with a mix of 400 and specific statuses. The first specific status wins; three 400s stay 400. (Task 3 theory `Validator_SeveralFailures_TheFirstSpecificStatusWins`.)
5. **Client abort during a paged stream.** A paged stream whose client aborts is not answered 500 and its connection is not aborted by the library: the exception goes back to the host. (Task 7 test `ExecuteAsync_RequestAborted_RethrowsWithoutAnswering`.)

## Rulings taken while planning

- **P1 — Helper name.** The shared helper is `HttpResultContext`, with `StatusCodeExtension(HttpContext)`. `HttpResults` clashes with the framework namespace `Microsoft.AspNetCore.Http.HttpResults`, and `StatusCodes` clashes with the framework class. The spec was updated before this plan.
- **P2 — Generator flow for AsyncPaged.** AspNetCore.AsyncPaged gets Xpandables.Generators through AspNetCore.Net, which references it with `PrivateAssets="none"`. That is the A1 pattern, so no direct reference is added.
- **P3 — OpenAPI and strings.** The OpenAPI convention describes a `Result<string>` value as `text/plain`, because the header writer sends a string as text. Every other value keeps the inferred content types.
- **P4 — `ObjectResult` branch.** The `ObjectResult` branch of `AsyncPagedEndpointFilter` stays. It is harmless and documented, and the spec does not ask to remove it.

---

### Task 0: Workspace

**Files:** `.superpowers/sdd/2026-10-02-aspnetcore-net-a2/{progress.md,green.sh,aotprobeweb.sh}` (git-ignored)

- [ ] **Step 1: Set up the workspace.**
  - Run `W=.superpowers/sdd/2026-10-02-aspnetcore-net-a2; mkdir -p $W`.
  - Copy the session scratchpad `green.sh` into `$W`. It computes its own workspace from its path, and takes `LIBS`, `TESTS` and an optional filter as its first argument.
  - Write `$W/aotprobeweb.sh`:

```bash
#!/bin/bash
# usage: aotprobeweb.sh — publishes AotProbe.Web Native AOT (linux-x64, clang) in the SDK container and runs it.
cd /c/Users/Kamersoft/Software/Xpandables.Net
W=$(dirname "$0" | sed 's#^/c/Users/Kamersoft/Software/Xpandables.Net/##')
MSYS_NO_PATHCONV=1 docker run --rm -v "C:/Users/Kamersoft/Software/Xpandables.Net:/src" -v xnet-nuget:/root/.nuget/packages -v xnet-aot:/aot -w /src mcr.microsoft.com/dotnet/sdk:10.0 bash -c "
apt-get update -qq >/dev/null && apt-get install -y -qq clang zlib1g-dev >/dev/null
dotnet publish AotProbe.Web/AotProbe.Web.csproj -r linux-x64 -c Release -p:TrimmerSingleWarn=false --artifacts-path /aot > /src/$W/AotProbe.Web-publish.log 2>&1; echo publish rc=\$?
echo \"warnings: \$(grep -cE 'warning (IL[23][0-9]{3}|X[A-Z]{2}[0-9]{3})' /src/$W/AotProbe.Web-publish.log)\"
/aot/publish/AotProbe.Web/release_linux-x64/AotProbe.Web; echo run rc=\$?
"
```

  - Write the ledger. Its first line is `# SDD ledger — plan: docs/superpowers/plans/2026-10-02-aspnetcore-net-a2.md`, followed by the rulings P1–P4 as `Task 0: Ruling:` lines.
- [ ] **Step 2: Baseline.** Define the full set once:

```bash
export LIBS="System.Net/System.Net.csproj AspNetCore.Net/AspNetCore.Net.csproj AspNetCore.AsyncPaged/AspNetCore.AsyncPaged.csproj AspNetCore.Mvc/AspNetCore.Mvc.csproj"
export TESTS="System.Net.Tests/System.Net.Tests.csproj AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj AspNetCore.AsyncPaged.Tests/AspNetCore.AsyncPaged.Tests.csproj AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj"
bash $W/green.sh
```

  Expected: 0 warnings and every test passes. Ledger the counts as `Task 0: baseline …`.

---

### Task 1: System.Net — member-less validation errors and an explicit exception title

**Files:**
- Modify: `System.Net/Collections/ValidationResultExtensions.cs`
- Modify: `System.Net/Results/ResultExtensions.cs:30-37,146` (remove `s_isDevelopment` and `IsDevelopmentEnvironment`; change the title rule)
- Test: `System.Net.Tests/ExceptionExtensionsTests.cs:66-75,148-160`
- Test: `System.Net.Tests/ResultExtensionsTests.cs:424-441` (replace the `IsDevelopmentEnvironment` theory)
- Test: `AspNetCore.Net.Tests/AspNetCoreCorrectnessTests.cs:29-38`

**Interfaces:**
- Produces: `public const string ValidationResultExtensions.ObjectLevelKey = "$"`.
- Produces: `Exception.ToResult(HttpStatusCode? statusCode = null, string? reason = null)` uses `reason ?? statusCode.Title` as the title (Task 2 relies on this).

- [ ] **Step 1: Write the failing tests.**
  - In `ExceptionExtensionsTests.cs`, rename `GetElementEntries_ValidationException_NoMembers_ReturnsEmpty` to `GetElementEntries_ValidationException_NoMembers_KeepsTheErrorAtTheObjectLevel`. Replace its assertion with:

```csharp
        // An error that names no member used to be dropped.
        ElementEntry entry = Assert.Single(entries);
        Assert.Equal(ValidationResultExtensions.ObjectLevelKey, entry.Key);
        Assert.Equal("Error", entry.Values.ToString());
```

  - Rename `GetElementEntries_MultipleValidationException_NullMemberNames_ReturnsEmpty` to `…_KeepsTheErrorAtTheObjectLevel`. Use the same three assertions with `"Global error"`.
  - In `ResultExtensionsTests.cs`, delete the comment and the theory `IsDevelopmentEnvironment_DefaultsToProductionWhenUnset`. Remove `using System.Reflection;` if nothing else uses it. Add:

```csharp
    [Fact] // A2: the title no longer depends on environment variables; a message is shown only when the caller passes it
    public void ToResult_Exception_TitleIsTheStatusTitleUnlessAReasonIsGiven()
    {
        InvalidOperationException exception = new("Password=hunter2");

        Assert.Equal(HttpStatusCode.InternalServerError.Title, exception.ToResult().Title);
        Assert.Equal("shown", exception.ToResult(reason: "shown").Title);
    }
```

  - In `AspNetCoreCorrectnessTests.cs`, replace the body of `Validator_FailureWithoutMemberErrors_StopsTheEndpoint` with:

```csharp
		(object? outcome, bool endpointRan, HttpContext context) = await ValidateAsync(
			new FixedValidator([new ValidationResult("Start must precede End.")]));

		Assert.False(endpointRan);
		string body = await ExecuteAsync(outcome, context);
		Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
		Assert.Contains("\"$\":[\"Start must precede End.\"]", body, StringComparison.Ordinal);
```

  - Directly after that test, add the archive test:

```csharp
	[Fact] // archive e118430e
	public void ValidationResultWithoutMembers_IsKeptInTheErrors()
	{
		Result result = new[] { new ValidationResult("Start must precede End.") }.ToResult();

		System.Collections.ElementEntry entry = Assert.Single(result.Errors);
		Assert.Equal(System.Collections.ValidationResultExtensions.ObjectLevelKey, entry.Key);
		Assert.Equal("Start must precede End.", entry.Values.ToString());
	}
```

- [ ] **Step 2: Run the tests to verify they fail.**

```bash
TESTS="System.Net.Tests/System.Net.Tests.csproj AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" LIBS="" bash $W/green.sh "FullyQualifiedName~ObjectLevel|FullyQualifiedName~TitleIsTheStatusTitle|FullyQualifiedName~WithoutMember"
```

  Expected: build error CS0117 (`ObjectLevelKey` does not exist). After a temporary stub of the constant, the tests fail on their assertions. Do not commit the stub.
- [ ] **Step 3: Implement.** In `ValidationResultExtensions.cs` (archive e118430e, with master's `[]` for the empty collection):

```csharp
	/// <remarks>An error that names no member (an <see cref="IValidatableObject"/> rule across several
	/// properties, for instance) is kept under <see cref="ObjectLevelKey"/>; it used to be dropped.</remarks>
	/// <returns>An <see cref="ElementCollection"/> containing one entry for each member name with the associated
	/// error message, or one entry under <see cref="ObjectLevelKey"/> when no member is named. Returns an empty
	/// collection if the error message is null.</returns>
	public static ElementCollection ToElementCollection(this ValidationResult validationResult)
	{
		ArgumentNullException.ThrowIfNull(validationResult);

		ElementEntry[] entries = [.. ToEntries(validationResult)];

		return entries.Length == 0
			? []
			: ElementCollection.With(entries);
	}

	/// <summary>
	/// Converts a sequence of <see cref="ValidationResult"/> instances to an <see cref="ElementCollection"/>.
	/// </summary>
	/// <remarks>Errors that name no member are kept under <see cref="ObjectLevelKey"/>.</remarks>
	/// <returns>An <see cref="ElementCollection"/> containing entries for all member names and error messages from the
	/// source validation results. Returns an empty collection if the source is empty or contains no
	/// valid entries.</returns>
	public static ElementCollection ToElementCollection(this IEnumerable<ValidationResult> source)
	{
		ArgumentNullException.ThrowIfNull(source);

		ElementEntry[] entries = [.. source
				.Where(s => s is not null)
				.SelectMany(ToEntries)];

		return entries.Length == 0
			? []
			: ElementCollection.With(entries);
	}

	/// <summary>
	/// The key under which an error that names no member is kept: <c>$</c>, the root of the validated object, as
	/// System.Text.Json and ASP.NET Core name it in their own errors.
	/// </summary>
	public const string ObjectLevelKey = "$";

	private static IEnumerable<ElementEntry> ToEntries(ValidationResult validationResult)
	{
		if (validationResult.ErrorMessage is not { } message)
		{
			yield break;
		}

		bool named = false;
		foreach (string member in validationResult.MemberNames ?? [])
		{
			if (!string.IsNullOrWhiteSpace(member))
			{
				named = true;
				yield return new ElementEntry(member, message);
			}
		}

		if (!named)
		{
			yield return new ElementEntry(ObjectLevelKey, message);
		}
	}
```

  In `ResultExtensions.cs`:
  - Delete `s_isDevelopment`, its comment and `IsDevelopmentEnvironment`.
  - The last return of `ToResult(this Exception …)` becomes `.WithTitle(reason ?? statusCode.Value.Title)`.
  - Its `<remarks>` becomes: "The exception message never reaches the result by itself: pass it as <paramref name="reason"/> when the audience may see it (AspNetCore.Net does so in development only). The exception is kept on the result."
  - The `reason` param doc becomes: "The title of the result. If <see langword="null"/>, the title of the status code is used."
- [ ] **Step 4: Run the tests to verify they pass.** Run the Step 2 command. Expected: PASS. Then run the two full test projects (`LIBS="System.Net/System.Net.csproj"`). Expected: 0 warnings, all pass.
  - A test that expected a title read from the environment is a finding of this task: fix it and ledger it.
- [ ] **Step 5: Commit.**

```bash
git add -A System.Net System.Net.Tests AspNetCore.Net.Tests
git commit -m "System.Net: member-less validation errors are kept under \$; an exception message reaches a title only when the caller passes it"
```

---

### Task 2: One exception mapping; optional problem-details service; cancellation; exception-handler status

**Files:**
- Create: `AspNetCore.Net/Http/HttpResultContext.cs`
- Modify: `AspNetCore.Net/Http/ResultMiddleware.cs`
- Modify: `AspNetCore.Net/Http/ResultEndpointFilter.cs:30-44`
- Modify: `AspNetCore.Net/Http/ResultProblemDetailsService.cs:62-80,109-114`
- Modify: `AspNetCore.Net/Http/ResultExtensions.cs:48-127,175-180`
- Test: `AspNetCore.Net.Tests/AspNetCoreCorrectnessTests.cs` (section "result middleware")
- Test: `AspNetCore.Net.Tests/ResultProblemDetailsServiceTests.cs`

**Interfaces:**
- Consumes: Task 1's `Exception.ToResult(statusCode, reason)` title rule.
- Produces: `internal static class HttpResultContext` with:
  - `bool IsDevelopment(HttpContext)`;
  - `IHttpStatusCodeExtension StatusCodeExtension(HttpContext)`;
  - `Result ToResult(Exception, HttpContext)`.
- Produces: `ResultMiddleware(ILoggerFactory, IProblemDetailsService? problemDetailsService = null)` and `ResultEndpointFilter(ILoggerFactory, IProblemDetailsService? problemDetailsService = null)`.

- [ ] **Step 1: Write the failing tests.**
  - In `AspNetCoreCorrectnessTests.cs`, add the following under `// ---- result middleware`. Add `using Microsoft.Extensions.Logging;` only if the compiler asks for it.

```csharp
	[Fact] // A2: without AddXResultProblemDetails nor a host environment, the middleware resolved nothing or threw on the error path
	public async Task ResultMiddleware_WithoutAHostEnvironmentOrProblemDetailsService_WritesTheProblem()
	{
		DefaultHttpContext context = new() { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
		context.Response.Body = new MemoryStream();
		ResultMiddleware sut = ActivatorUtilities.CreateInstance<ResultMiddleware>(context.RequestServices);

		await sut.InvokeAsync(context, _ => throw new KeyNotFoundException("no order 42"));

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
		Assert.Contains("\"Order order\"", body, StringComparison.Ordinal);
		Assert.Equal(echoed, body.Contains("Failed to read", StringComparison.Ordinal));
	}
```

  - In `ResultProblemDetailsServiceTests.cs`, add the tests and the helper below. Add the usings `using System.Reflection;` and `using Microsoft.AspNetCore.Hosting;` if they are missing.

```csharp
    [Fact] // A2: ASP.NET Core's exception handler supplies Status = 500 with the exception; the status counted as populated details
    public async Task TryWriteAsync_ExceptionHandlerProblem_TakesTheExceptionStatus()
    {
        (ProblemDetails problem, HttpContext context) = await WriteAsync(new ProblemDetails { Status = 500 }, new KeyNotFoundException("no order 42"));

        Assert.Equal(404, problem.Status);
        Assert.Equal(404, context.Response.StatusCode);
    }

    [Fact] // A2: the service lacked the middleware's unwrapping and binding branches
    public async Task TryWriteAsync_WrappedOrBindingException_IsMappedAsByTheMiddleware()
    {
        (ProblemDetails wrapped, _) = await WriteAsync(new ProblemDetails { Status = 500 }, new TargetInvocationException(new KeyNotFoundException("no order 42")));
        (ProblemDetails binding, _) = await WriteAsync(new ProblemDetails { Status = 500 }, new BadHttpRequestException("Required parameter \"int id\" was not provided from query string."));

        Assert.Equal(404, wrapped.Status);
        Assert.Equal(400, binding.Status);
    }

    [Fact] // A2 review focus: a problem the application described is its own
    public async Task TryWriteAsync_ProblemWithATitle_IsKept()
    {
        (ProblemDetails problem, _) = await WriteAsync(new ProblemDetails { Status = 500, Title = "Custom" }, new KeyNotFoundException("no order 42"));

        Assert.Equal(500, problem.Status);
        Assert.Equal("Custom", problem.Title);
    }

    private static async Task<(ProblemDetails Problem, HttpContext Context)> WriteAsync(ProblemDetails problemDetails, Exception exception)
    {
        var sut = new ResultProblemDetailsService([new TestProblemDetailsWriter(canWrite: true)]);
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
        var pdContext = new ProblemDetailsContext { HttpContext = context, ProblemDetails = problemDetails, Exception = exception };

        await sut.TryWriteAsync(pdContext);

        return (pdContext.ProblemDetails, context);
    }
```

- [ ] **Step 2: Run the tests to verify they fail.**

```bash
LIBS="" TESTS="AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash $W/green.sh "FullyQualifiedName~ResultMiddleware|FullyQualifiedName~ResultEndpointFilter_Without|FullyQualifiedName~ResultProblemDetailsServiceTests"
```

  Expected failures:
  - `WithoutAHostEnvironment…` and `ResultEndpointFilter_WithoutAProblemDetailsService…`: `InvalidOperationException` (unable to resolve `IProblemDetailsService`).
  - `CancellationNotCausedByTheRequest`: the exception escapes.
  - `BadHttpRequest` (Production): the message is echoed.
  - `ExceptionHandlerProblem` and `WrappedOrBindingException`: status 500.
  - `RequestAborted`, `UnauthorizedAccess`, `ProblemWithATitle` and `BadHttpRequest` (Development) already pass. They are pins.
- [ ] **Step 3: Implement.** Create `AspNetCore.Net/Http/HttpResultContext.cs`, with the repository's license header copied from a sibling file:

```csharp
using System.Net;
using System.Reflection;
using System.Results;

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// What the result middleware, the problem details service and the result extensions read from the request: the host
/// environment, the status texts, and the failure an exception becomes.
/// </summary>
/// <remarks>The middleware and the problem details service each had their own mapping, and the service's lacked the
/// unwrapping of <see cref="TargetInvocationException"/> and the binding errors.</remarks>
internal static class HttpResultContext
{
	private static readonly HttpStatusCodeExtension s_statusCodeExtension = new();

	/// <summary>Whether the host runs in development, as its <see cref="IWebHostEnvironment"/> says; a host without one
	/// is not.</summary>
	internal static bool IsDevelopment(HttpContext context) =>
		context.RequestServices.GetService<IWebHostEnvironment>()?.IsDevelopment() ?? false;

	/// <summary>The registered status texts, or the default ones (shared: the default is stateless).</summary>
	internal static IHttpStatusCodeExtension StatusCodeExtension(HttpContext context) =>
		context.RequestServices.GetService<IHttpStatusCodeExtension>() ?? s_statusCodeExtension;

	/// <summary>The failure <paramref name="exception"/> becomes; its message only in development.</summary>
	internal static Result ToResult(Exception exception, HttpContext context)
	{
		if (exception is TargetInvocationException { InnerException: { } inner })
		{
			exception = inner;
		}

		return exception switch
		{
			BadHttpRequestException badHttpRequest => badHttpRequest.ToResult(context),
			ResultException resultException => resultException.Result,
			_ => FromException(exception, context)
		};
	}

	private static Result FromException(Exception exception, HttpContext context)
	{
		HttpStatusCode statusCode = exception.GetHttpStatusCode();

		// System.Net maps a cancellation to 499 (the client closed the request). One the request did not cause — an
		// application token — is a server failure, unless it is a timeout (504).
		if (exception is OperationCanceledException && statusCode != HttpStatusCode.GatewayTimeout)
		{
			statusCode = HttpStatusCode.InternalServerError;
		}

		return exception.ToResult(statusCode, IsDevelopment(context) ? exception.Message : null);
	}
}
```

  - **`ResultMiddleware.cs`:**
    - The constructor parameter becomes `IProblemDetailsService? problemDetailsService = null`, with the doc "The problem details service; when none is registered the problem details are written as JSON.". Drop its `ThrowIfNull`, and the field becomes `IProblemDetailsService?`.
    - Delete the private `ToResult`, and the `System.Net`, `System.Reflection`, `Microsoft.AspNetCore.Hosting`, `Microsoft.Extensions.DependencyInjection` and `Microsoft.Extensions.Hosting` usings that become unused.
    - The body of `InvokeAsync` becomes:

```csharp
		try
		{
			await next(context).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
			when (context.RequestAborted.IsCancellationRequested)
		{
			// The client is gone: there is no one to answer.
			throw;
		}
		catch (Exception exception)
			when (!context.Response.HasStarted)
		{
			ResultLog.LogUnhandledException(
				_logger,
				context.Request.Method,
				context.Request.Path,
				exception);

			await ResultFailureWriter
				.WriteAsync(context, HttpResultContext.ToResult(exception, context), exception, _problemDetailsService)
				.ConfigureAwait(false);
		}
```

  - **`ResultEndpointFilter.cs`:** apply the same constructor change (the parameter is optional and nullable, with no `ThrowIfNull`).
  - **`ResultProblemDetailsService.cs`:**
    - The exception branch becomes `context.ProblemDetails = HttpResultContext.ToResult(context.Exception, context.HttpContext).ToProblemDetails(context.HttpContext);`.
    - The else branch reads `IHttpStatusCodeExtension statusCodeExtension = HttpResultContext.StatusCodeExtension(context.HttpContext);`.
    - Remove the `problemDetails.Status is not null ||` line from `IsPopulated`. Its remark gains: "A status alone is not information: ASP.NET Core's exception handler supplies 500 with every exception."
    - Remove the usings that become unused.
  - **`ResultExtensions.cs` (AspNetCore.Net):**
    - In `ToResult(BadHttpRequestException …)`, the extension and the environment become `IHttpStatusCodeExtension statusCodeExtension = HttpResultContext.StatusCodeExtension(context);` and `bool isDevelopment = HttpResultContext.IsDevelopment(context);`. Drop the old comment block about environment variables.
    - The parsed branch's message becomes:

```csharp
			// Outside development the framework's message (types, binding sources) stays on the server.
			string errorMessage = isDevelopment
				? exception.Message
					.Replace("\\", string.Empty, StringComparison.InvariantCulture)
					.Replace("\"", string.Empty, StringComparison.InvariantCulture)
				: statusCodeExtension.GetDetail(statusCode);
```

    - Update the method `<remarks>`: "Outside development neither the detail nor the per-parameter error carries the framework's message."
    - In `ToProblemDetails`, use `HttpResultContext.StatusCodeExtension(context)` and `HttpResultContext.IsDevelopment(context)`. `GetRequiredService<IWebHostEnvironment>()` used to throw in a host without one.
    - Remove the usings that become unused.
- [ ] **Step 4: Run the tests to verify they pass.**
  - Run the Step 2 command. Expected: PASS.
  - Then run the full set: `bash $W/green.sh` with the Task 0 `LIBS`/`TESTS`. Expected: 0 warnings, all pass. `NoReflectionTests` passes because `HttpResultContext` uses no forbidden token.
- [ ] **Step 5: Commit.**

```bash
git add -A AspNetCore.Net AspNetCore.Net.Tests
git commit -m "AspNetCore.Net: one exception mapping for the middleware and the problem details service; optional problem details service; non-request cancellations answered; exception-handler status kept from the exception"
```

---

### Task 3: A specific validation status wins over 400

**Files:**
- Modify: `AspNetCore.Net/Http/ResultEndpointValidator.cs:73-77,128-129`
- Test: `AspNetCore.Net.Tests/AspNetCoreCorrectnessTests.cs` (section "validation", plus a provider double)

**Interfaces:** none new.

- [ ] **Step 1: Write the failing test.** Add it under the validation section. Add the provider double with the other doubles.

```csharp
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

	/// <summary>One validator per argument, in order.</summary>
	internal sealed class SequenceValidatorProvider(IValidator[] validators) : IValidatorProvider
	{
		private int _next;

		public IValidator? TryGetValidator(Type type) => validators[_next++];

		public IValidator? TryGetValidator<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.AllProperties)] TArgument>()
			where TArgument : class, IRequiresValidation => validators[_next++];
	}
```

- [ ] **Step 2: Run it to verify it fails.**

```bash
LIBS="" TESTS="AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash $W/green.sh "FullyQualifiedName~TheFirstSpecificStatusWins"
```

  Expected: the first two rows fail with 400 instead of 404. The other two pass.
- [ ] **Step 3: Implement.** Replace `Combine`, and add `using System.Net;`:

```csharp
	/// <summary>Merges <paramref name="failure"/> into the failures so far: errors accumulate; the status is the first
	/// one other than 400 — the generic status of a rule gives way to a validator's specific 403, 404 or 409.</summary>
	private static Result Combine(Result? current, Result failure)
	{
		if (current is null)
		{
			return failure;
		}

		Result merged = current.Merge(failure);
		return current.StatusCode == HttpStatusCode.BadRequest && failure.StatusCode != HttpStatusCode.BadRequest
			? merged.WithStatusCode(failure.StatusCode)
			: merged;
	}
```

  In the `ApplyValidationAsync` remarks, replace "the first failure sets the status (…)" with "the first status other than 400 is kept (a <see cref="ResultException"/> carrying 409 stays 409 whatever its position) and every failure adds its errors".
- [ ] **Step 4: Run the tests to verify they pass.** Run the Step 2 command, then the whole AspNetCore.Net.Tests project. Expected: PASS.
- [ ] **Step 5: Commit.**

```bash
git add -A AspNetCore.Net AspNetCore.Net.Tests
git commit -m "Endpoint validation: the first specific status wins over 400"
```

---

### Task 4: `ResultHeaderWriter` — ASCII header values, escaped `Location`, no `WWW-Authenticate`

**Files:**
- Modify: `AspNetCore.Net/Http/ResultHeaderWriter.cs`
- Test: `AspNetCore.Net.Tests/ResultHeaderWriterTests.cs`

**Interfaces:** Produces `internal static string ResultHeaderWriter.ToHeaderValue(Uri location)`. It is internal, and `InternalsVisibleTo` already covers the tests. If it does not, test it through `WriteAsync` only.

- [ ] **Step 1: Write the failing tests.** Add them to `ResultHeaderWriterTests.cs`, with the usings `using Microsoft.Extensions.DependencyInjection;` and `using Microsoft.AspNetCore.Authentication.Cookies;` if needed:

```csharp
    [Theory] // A2: Kestrel throws on a non-ASCII or control character, turning a handled result into a 500
    [InlineData("café", false)]
    [InlineData("a\u0001b", false)]
    [InlineData("a\tb", true)]
    [InlineData("plain value", true)]
    public async Task WriteAsync_HeaderValue_IsWrittenOnlyWhenVisibleAscii(string value, bool written)
    {
        var context = new DefaultHttpContext();

        await new ResultHeaderWriter().WriteAsync(context, Result.Success().WithHeader("X-Name", value));

        Assert.Equal(written, context.Response.Headers.ContainsKey("X-Name"));
    }

    [Theory] // A2: Uri.ToString() is unescaped (the kind is explicit: on Unix "/x" with RelativeOrAbsolute is a file URI)
    [InlineData("https://exämple.com/commandes/é?q=ü", UriKind.Absolute, "https://xn--exmple-cua.com/commandes/%C3%A9?q=%C3%BC")]
    [InlineData("/commandes/é", UriKind.Relative, "/commandes/%C3%A9")]
    [InlineData("/a b", UriKind.Relative, "/a%20b")]
    public async Task WriteAsync_NonAsciiLocation_IsEscaped(string location, UriKind kind, string expected)
    {
        var context = new DefaultHttpContext();

        await new ResultHeaderWriter().WriteAsync(context, Result.Success().WithLocation(new Uri(location, kind)));

        Assert.Equal(expected, context.Response.Headers.Location);
    }

    [Fact] // A2 review focus: an escaped relative location is not escaped again
    public async Task WriteAsync_EscapedRelativeLocation_IsWrittenAsIs()
    {
        var context = new DefaultHttpContext();

        await new ResultHeaderWriter().WriteAsync(context, Result.Success().WithLocation(new Uri("/a%20b?x=1", UriKind.Relative)));

        Assert.Equal("/a%20b?x=1", context.Response.Headers.Location);
    }

    [Fact] // A2 (owner ruling): the challenge is the authentication handler's; the library echoed the request Host as realm
    public async Task WriteAsync_Unauthorized_WritesNoChallenge()
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().AddAuthentication().AddCookie().Services.BuildServiceProvider()
        };
        context.Request.Host = new HostString("attacker.example");

        await new ResultHeaderWriter().WriteAsync(context, Result.Failure(HttpStatusCode.Unauthorized));

        Assert.Equal(0, context.Response.Headers.WWWAuthenticate.Count);
    }
```

- [ ] **Step 2: Run them to verify they fail.**

```bash
LIBS="" TESTS="AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash $W/green.sh "FullyQualifiedName~ResultHeaderWriterTests"
```

  Expected failures: `café`, `\u0001`, the three `Location` rows, and `WritesNoChallenge`. The tab, plain-value and escaped-relative rows pass. They are pins.
- [ ] **Step 3: Implement.** In `ResultHeaderWriter.cs`:
  - The `Location` assignment becomes `context.Response.Headers.Location = ToHeaderValue(info.Location);`.
  - Delete the whole `if (info.StatusCode == HttpStatusCode.Unauthorized) { … }` block.
  - `WriteAsync` no longer awaits anything. Make it non-async: return `Task.CompletedTask` on both paths, keep the null checks, and keep the `HasStarted` early return.
  - Remove the `Microsoft.AspNetCore.Authentication` and `Microsoft.Net.Http.Headers` usings if they become unused. `MediaTypeHeaderValue` is still used by `IsJson`, so keep that namespace.
  - Update the class remarks: "Writes the status, the content type of a success with a body, the location and the result's headers; header values that are not visible ASCII are dropped. It writes no authentication challenge: that is the authentication handler's (a 401 from a result carries none)."
  - Add the helpers below, with `using System.Globalization;` and `using System.Text;`:

```csharp
	private static bool IsValidHeaderValue(string? value) =>
		value is null || value.All(static c => c is '\t' or (>= ' ' and <= '~'));

	/// <summary>
	/// <paramref name="location"/> as a header value: visible ASCII only, as Kestrel requires. An absolute URI is its
	/// escaped form with the host in IDN form; a relative one has its other characters percent-encoded as UTF-8, and
	/// what is already escaped is left as is.
	/// </summary>
	internal static string ToHeaderValue(Uri location)
	{
		if (location.IsAbsoluteUri)
		{
			return location.Host.All(char.IsAscii)
				? location.AbsoluteUri
				: new UriBuilder(location) { Host = location.IdnHost }.Uri.AbsoluteUri;
		}

		string value = location.OriginalString;
		if (value.All(static c => c is > ' ' and <= '~'))
		{
			return value;
		}

		StringBuilder builder = new(value.Length * 3);
		Span<byte> utf8 = stackalloc byte[4];
		foreach (Rune rune in value.EnumerateRunes())
		{
			if (rune.Value is > ' ' and <= '~')
			{
				builder.Append((char)rune.Value);
				continue;
			}

			int length = rune.EncodeToUtf8(utf8);
			for (int index = 0; index < length; index++)
			{
				builder.Append('%').Append(utf8[index].ToString("X2", CultureInfo.InvariantCulture));
			}
		}

		return builder.ToString();
	}
```

- [ ] **Step 4: Run the tests to verify they pass.** Run the Step 2 command, then the whole set (Mvc included: it shares the writer). Expected: PASS and 0 warnings.
  - If a test elsewhere asserted the old challenge or the `Uri.ToString()` form, it is part of this change. Update it and ledger it.
- [ ] **Step 5: Commit.**

```bash
git add -A AspNetCore.Net AspNetCore.Net.Tests
git commit -m "ResultHeaderWriter: visible-ASCII header values, escaped Location, no WWW-Authenticate"
```

---

### Task 5: `EventContextMiddleware` — options per request, identifiers the event tables can hold

**Files:**
- Modify: `AspNetCore.Net/EventContextMiddleware.cs`
- Test: create `AspNetCore.Net.Tests/EventContextMiddlewareTests.cs`

**Interfaces:**
- Produces: `public EventContextMiddleware(ICorrelationContextAccessor, IOptionsMonitor<EventContextOptions>)`. It no longer derives from `Disposable`.

- [ ] **Step 1: Write the failing tests.** Create `AspNetCore.Net.Tests/EventContextMiddlewareTests.cs`:

```csharp
namespace AspNetCore.Net.Tests;

using System.Diagnostics;

using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

/// <summary>A2: the identifiers end up in the event tables' 100-character columns (Xpandables.Events E2a).</summary>
public sealed class EventContextMiddlewareTests
{
	[Theory] // a longer header failed every event append
	[InlineData(100, true)]
	[InlineData(101, false)]
	public async Task CorrelationHeader_LongerThanTheEventColumns_IsRejected(int length, bool kept)
	{
		string value = new('a', length);

		(CorrelationContext seen, HttpContext context) = await InvokeAsync(new() { ["traceparent"] = value });

		Assert.Equal(kept ? value : null, seen.CorrelationId);
		Assert.Equal(kept, context.Response.Headers.ContainsKey("traceparent"));
	}

	[Fact]
	public async Task CausationHeader_WithAControlCharacter_IsRejected()
	{
		(CorrelationContext seen, _) = await InvokeAsync(new() { ["X-Causation-Id"] = "abc\u0001" });

		Assert.Null(seen.CausationId);
	}

	[Fact]
	public async Task RejectedCorrelationHeader_FallsBackToTheActivity()
	{
		using Activity activity = new Activity("a2").SetIdFormat(ActivityIdFormat.W3C).Start();

		(CorrelationContext seen, _) = await InvokeAsync(new() { ["traceparent"] = new string('a', 101) });

		Assert.Equal(activity.Id, seen.CorrelationId);
	}

	[Fact] // the middleware is transient: it subscribed to OnChange on every request, and missed the changes it did not see
	public async Task Options_AreReadPerRequest_WithoutSubscribing()
	{
		AsyncLocalCorrelationContextAccessor accessor = new();
		CountingOptionsMonitor monitor = new(new EventContextOptions { CorrelationIdHeaderName = "X-First" });
		EventContextMiddleware sut = new(accessor, monitor);
		monitor.Value = new EventContextOptions { CorrelationIdHeaderName = "X-Second" };
		DefaultHttpContext context = new();
		context.Request.Headers["X-Second"] = "abc";
		CorrelationContext seen = default;

		await sut.InvokeAsync(context, _ =>
		{
			seen = accessor.Current;
			return Task.CompletedTask;
		});

		Assert.Equal("abc", seen.CorrelationId);
		Assert.Equal(0, monitor.Subscriptions);
	}

	private static async Task<(CorrelationContext Seen, HttpContext Context)> InvokeAsync(Dictionary<string, string> headers)
	{
		AsyncLocalCorrelationContextAccessor accessor = new();
		EventContextMiddleware sut = new(accessor, new CountingOptionsMonitor(new EventContextOptions()));
		DefaultHttpContext context = new();
		foreach ((string name, string value) in headers)
		{
			context.Request.Headers[name] = value;
		}

		CorrelationContext seen = default;
		await sut.InvokeAsync(context, _ =>
		{
			seen = accessor.Current;
			return Task.CompletedTask;
		});

		return (seen, context);
	}

	private sealed class CountingOptionsMonitor(EventContextOptions value) : IOptionsMonitor<EventContextOptions>
	{
		public EventContextOptions Value { get; set; } = value;

		public int Subscriptions { get; private set; }

		public EventContextOptions CurrentValue => Value;

		public EventContextOptions Get(string? name) => Value;

		public IDisposable? OnChange(Action<EventContextOptions, string?> listener)
		{
			Subscriptions++;
			return null;
		}
	}
}
```

- [ ] **Step 2: Run them to verify they fail.**

```bash
LIBS="" TESTS="AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash $W/green.sh "FullyQualifiedName~EventContextMiddlewareTests"
```

  Expected failures: row 101, the control-character test, the activity fallback and `Options_AreReadPerRequest`. Row 100 passes.
- [ ] **Step 3: Implement.** Rewrite the class body:
  - Keep the license header and the class summary.
  - The remarks gain: "Identifiers longer than 100 characters (the width of the event tables' columns) or with characters outside visible ASCII are ignored: the correlation falls back to the current activity's id."

```csharp
public sealed class EventContextMiddleware : IMiddleware
{
	/// <summary>The width of the event tables' <c>CorrelationId</c> and <c>CausationId</c> columns (Xpandables.Events).</summary>
	private const int MaxIdentifierLength = 100;

	private readonly ICorrelationContextAccessor _contextAccessor;
	private readonly IOptionsMonitor<EventContextOptions> _options;

	/// <summary>
	/// Initializes a new instance of the EventContextMiddleware class with the specified event context accessor and
	/// options.
	/// </summary>
	/// <param name="contextAccessor">The accessor used to retrieve and manage the current event context.</param>
	/// <param name="options">The options monitor; its current value is read on each request.</param>
	/// <exception cref="ArgumentNullException">Thrown if contextAccessor or options is null.</exception>
	public EventContextMiddleware(
		ICorrelationContextAccessor contextAccessor,
		IOptionsMonitor<EventContextOptions> options)
	{
		_contextAccessor = contextAccessor ?? throw new ArgumentNullException(nameof(contextAccessor));
		_options = options ?? throw new ArgumentNullException(nameof(options));
	}

	/// <inheritdoc/>
	public async Task InvokeAsync(HttpContext context, RequestDelegate next)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(next);

		// Read per request: the middleware is transient, so a subscription to changes was made on every request.
		EventContextOptions options = _options.CurrentValue;

		string? correlationValue =
			Identifier(ReadHeaderValue(context, options.CorrelationIdHeaderName)) ??
			Identifier(Activity.Current?.Id);

		string? causationValue = Identifier(ReadHeaderValue(context, options.CausationIdHeaderName));

		var eventContext = new CorrelationContext
		{
			CorrelationId = correlationValue,
			CausationId = causationValue
		};

		using IDisposable _ = _contextAccessor.BeginScope(eventContext);

		if (correlationValue is not null)
		{
			context.Response.Headers[options.CorrelationIdHeaderName] = correlationValue;
		}

		await next(context).ConfigureAwait(false);
	}

	private static string? ReadHeaderValue(HttpContext httpContext, string headerName) =>
		httpContext.Request.Headers.TryGetValue(headerName, out StringValues values) && values.Count > 0 ? values[0] : null;

	/// <summary>
	/// <paramref name="value"/> when the event tables can hold it — 1 to 100 visible ASCII characters — otherwise
	/// <see langword="null"/>: a longer header failed every event append, and is not echoed back either.
	/// </summary>
	private static string? Identifier(string? value) =>
		value is { Length: > 0 and <= MaxIdentifierLength } && value.All(static c => c is > ' ' and <= '~')
			? value
			: null;
}
```

  - The W3C comment of the deleted `GetTraceParentFromActivity` moves above `Identifier(Activity.Current?.Id)` as `// activity.Id is the W3C "traceparent" when the id format is W3C.`
- [ ] **Step 4: Run the tests to verify they pass.** Run the Step 2 command, then the whole AspNetCore.Net.Tests project (`ServiceCollectionExtensionsTests` registers and resolves the middleware). Expected: PASS and 0 warnings.
- [ ] **Step 5: Commit.**

```bash
git add -A AspNetCore.Net AspNetCore.Net.Tests
git commit -m "EventContextMiddleware: options read per request, identifiers limited to what the event tables hold"
```

---

### Task 6: OpenAPI — `WithXResultSupport` describes the value, not `Result<T>`

**Files:**
- Create: `AspNetCore.Net/Http/ResultResponseMetadata.cs`
- Modify: `AspNetCore.Net/DependencyInjection/ServiceCollectionExtensions.cs:381-387`
- Test: `AspNetCore.Net.Tests/ServiceCollectionExtensionsTests.cs`

**Interfaces:** Produces `internal static class ResultResponseMetadata` with `void Unwrap(EndpointBuilder endpoint)`.

- [ ] **Step 1: Write the failing test.** Add it to `ServiceCollectionExtensionsTests.cs`, with `using Microsoft.AspNetCore.Http.Metadata;`:

```csharp
	[Fact] // A2: the inferred metadata described Result<T>'s members as the response body
	public void WithXResultSupport_DescribesTheValueNotTheResult()
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
		using WebApplication app = builder.Build();
		app.MapGet("/number", () => Result.Success(42)).WithXResultSupport();
		app.MapGet("/text", () => Result.Success("hello")).WithXResultSupport();
		app.MapGet("/nothing", () => Result.Success()).WithXResultSupport();

		Endpoint[] endpoints = [.. ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)];
		IProducesResponseTypeMetadata Produced(string route) => Assert.Single(
			endpoints.Single(endpoint => endpoint is RouteEndpoint { RoutePattern.RawText: { } raw } && raw == route)
				.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>(),
			metadata => metadata.StatusCode == StatusCodes.Status200OK);

		Assert.Equal(typeof(int), Produced("/number").Type);
		Assert.Contains("application/json", Produced("/number").ContentTypes);
		Assert.Equal(typeof(string), Produced("/text").Type);
		Assert.Equal(["text/plain"], Produced("/text").ContentTypes);
		Assert.Null(Produced("/nothing").Type);
	}
```

- [ ] **Step 2: Run it to verify it fails.**

```bash
LIBS="" TESTS="AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash $W/green.sh "FullyQualifiedName~DescribesTheValueNotTheResult"
```

  Expected: FAIL. The type is `Result<int>`.
- [ ] **Step 3: Implement.** Create `AspNetCore.Net/Http/ResultResponseMetadata.cs`, with the license header:

```csharp
using System.Results;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Metadata;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Describes what a result endpoint sends: the value of a <see cref="Result{TValue}"/>, not the result.
/// </summary>
/// <remarks>The Request Delegate Generator describes the returned type, but the result filter writes the value (or
/// problem details), so OpenAPI documents showed the result's members as the response body. A <see cref="Result"/>
/// without value is described without a body. The failure statuses depend on the endpoint: declare them with
/// <c>Produces400BadRequest</c>… .</remarks>
internal static class ResultResponseMetadata
{
	internal static void Unwrap(EndpointBuilder endpoint)
	{
		IList<object> metadata = endpoint.Metadata;
		for (int index = 0; index < metadata.Count; index++)
		{
			if (metadata[index] is IProducesResponseTypeMetadata { Type: { } type } produces
				&& TryGetValueType(type, out Type? valueType))
			{
				// A string value is written as text (ResultHeaderWriter), whatever the endpoint declared.
				string[] contentTypes = valueType is null ? []
					: valueType == typeof(string) ? ["text/plain"]
					: [.. produces.ContentTypes];

				metadata[index] = new ProducesResponseTypeMetadata(produces.StatusCode, valueType, contentTypes);
			}
		}
	}

	/// <summary>Whether <paramref name="type"/> is a result, and the type of its value (<see langword="null"/> for none).</summary>
	private static bool TryGetValueType(Type type, out Type? valueType)
	{
		valueType = null;
		if (type == typeof(Result))
		{
			return true;
		}

		if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Result<>))
		{
			valueType = type.GetGenericArguments()[0];
			return true;
		}

		return false;
	}
}
```

  In `ServiceCollectionExtensions.cs`, `WithXResultSupport` becomes:

```csharp
	/// <summary>
	/// Configures the builder to use the Result pattern API features: the result filter, and response metadata that
	/// describes the result's value rather than the result (OpenAPI).
	/// </summary>
	/// <returns>The builder instance configured with Result pattern API support.</returns>
	public static TBuilder WithXResultSupport<TBuilder>(this TBuilder builder)
		where TBuilder : IEndpointConventionBuilder
	{
		ArgumentNullException.ThrowIfNull(builder);

		builder.AddEndpointFilter<TBuilder, ResultEndpointFilter>();
		builder.Finally(ResultResponseMetadata.Unwrap);
		return builder;
	}
```

- [ ] **Step 4: Run the tests to verify they pass.** Run the Step 2 command, then the whole AspNetCore.Net.Tests project. Expected: PASS and 0 warnings.
  - `GetGenericTypeDefinition` and `GetGenericArguments` are not on the `NoReflectionTests` list, and they are AOT-safe. Task 8 proves the latter under Native AOT.
- [ ] **Step 5: Commit.**

```bash
git add -A AspNetCore.Net AspNetCore.Net.Tests
git commit -m "WithXResultSupport: response metadata describes the result's value"
```

---

### Task 7: AspNetCore.AsyncPaged — failures while streaming, docs, version

**Files:**
- Modify: `AspNetCore.AsyncPaged/Http/AsyncPagedResult.cs:58-80`
- Modify: `AspNetCore.AsyncPaged/Http/AsyncPagedExtensions.cs:28-35`
- Modify: `AspNetCore.AsyncPaged/DependencyInjection/ServiceCollectionExtensions.cs:43-48`
- Modify: `AspNetCore.AsyncPaged/AspNetCore.AsyncPaged.csproj:52-55`
- Modify: `AspNetCore.AsyncPaged/README.md`
- Test: `AspNetCore.AsyncPaged.Tests/AsyncPagedResultTests.cs`

**Interfaces:** none new.

- [ ] **Step 1: Write the failing tests.**
  - In `AsyncPagedResultTests.cs`, change `FaultingAsyncPagedEnumerable<T>` to `file sealed class FaultingAsyncPagedEnumerable<T>(Exception? exception = null)`. Its `GetAsyncEnumerator` returns `new FaultingAsyncPagedEnumerator<T>(exception)`.
  - Change `FaultingAsyncPagedEnumerator<T>` to take `(Exception? exception)`. Its `MoveNextAsync` throws `exception ?? new InvalidOperationException("Enumeration failed")`.
  - Add the feature doubles and the tests, with `using Microsoft.AspNetCore.Http.Features;`:

```csharp
    [Fact] // A2: the serializer flushes each batch, so a late failure found the response started and ended it normally — a truncated body that looked complete
    public async Task ExecuteAsync_FailureAfterTheResponseStarted_AbortsTheConnection()
    {
        var sut = new AsyncPagedResult<string>(new FaultingAsyncPagedEnumerable<string>(), new FakeJsonSerializerContext());
        (DefaultHttpContext httpContext, TrackingLifetimeFeature lifetime) = CreateContext(started: true);

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.ExecuteAsync(httpContext));

        Assert.True(lifetime.Aborted);
    }

    [Fact] // A2
    public async Task ExecuteAsync_FailureBeforeTheResponseStarted_Answers500()
    {
        var sut = new AsyncPagedResult<string>(new FaultingAsyncPagedEnumerable<string>(), new FakeJsonSerializerContext());
        (DefaultHttpContext httpContext, TrackingLifetimeFeature lifetime) = CreateContext(started: false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.ExecuteAsync(httpContext));

        Assert.Equal(StatusCodes.Status500InternalServerError, httpContext.Response.StatusCode);
        Assert.False(lifetime.Aborted);
    }

    [Fact] // A2: every OperationCanceledException was rethrown untouched, even one the request did not cause
    public async Task ExecuteAsync_CancellationNotCausedByTheRequest_Answers500()
    {
        var sut = new AsyncPagedResult<string>(new FaultingAsyncPagedEnumerable<string>(new OperationCanceledException()), new FakeJsonSerializerContext());
        (DefaultHttpContext httpContext, _) = CreateContext(started: false);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sut.ExecuteAsync(httpContext));

        Assert.Equal(StatusCodes.Status500InternalServerError, httpContext.Response.StatusCode);
    }

    [Fact] // A2 review focus: the client is gone; nothing is answered and the host handles the abort
    public async Task ExecuteAsync_RequestAborted_RethrowsWithoutAnswering()
    {
        var sut = new AsyncPagedResult<string>(new FaultingAsyncPagedEnumerable<string>(new OperationCanceledException()), new FakeJsonSerializerContext());
        (DefaultHttpContext httpContext, TrackingLifetimeFeature lifetime) = CreateContext(started: true);
        lifetime.RequestAborted = new CancellationToken(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sut.ExecuteAsync(httpContext));

        Assert.False(lifetime.Aborted);
    }

    private static (DefaultHttpContext Context, TrackingLifetimeFeature Lifetime) CreateContext(bool started)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Response.Body = new MemoryStream();
        if (started)
        {
            httpContext.Features.Set<IHttpResponseFeature>(new StartedResponseFeature());
        }

        TrackingLifetimeFeature lifetime = new();
        httpContext.Features.Set<IHttpRequestLifetimeFeature>(lifetime);
        return (httpContext, lifetime);
    }

    private sealed class StartedResponseFeature : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }

    private sealed class TrackingLifetimeFeature : IHttpRequestLifetimeFeature
    {
        public bool Aborted { get; private set; }

        public CancellationToken RequestAborted { get; set; }

        public void Abort() => Aborted = true;
    }
```

- [ ] **Step 2: Run them to verify they fail.**

```bash
LIBS="" TESTS="AspNetCore.AsyncPaged.Tests/AspNetCore.AsyncPaged.Tests.csproj" bash $W/green.sh "FullyQualifiedName~AsyncPagedResultTests"
```

  Expected failures: `AbortsTheConnection` (not aborted) and `CancellationNotCausedByTheRequest_Answers500` (status 200). The other two pass. They are pins.
- [ ] **Step 3: Implement.**
  - **`AsyncPagedResult.cs`.** Replace the two catch blocks with:

```csharp
		catch (Exception)
			when (!cancellationToken.IsCancellationRequested)
		{
			if (httpContext.Response.HasStarted)
			{
				// The serializer flushes each batch, so the status and part of the page are on the wire. Ending the
				// response normally would hand the client a truncated body that looks complete: abort the connection.
				httpContext.Abort();
			}
			else
			{
				httpContext.Response.Clear();
				httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
			}

			throw;
		}
```

    A cancellation of `RequestAborted` passes through untouched: the client is gone. Update the class remarks with one sentence: "A failure before the first flush is answered 500 (and rethrown for the result middleware); after it, the connection is aborted."
  - **`AsyncPagedExtensions.cs`.** The `jsonSerializerContext` param doc becomes "The JSON serializer context that provides the item type's metadata. Cannot be null." Add `/// <exception cref="ArgumentNullException">Thrown if <paramref name="enumerable"/> or <paramref name="jsonSerializerContext"/> is null.</exception>`.
  - **`ServiceCollectionExtensions.cs`.** The summary of the `RouteHandlerBuilder` overload becomes "Adds the asynchronous paged result filter to the route handler: an <see cref=\"IAsyncPagedEnumerable{T}\"/> the endpoint returns is streamed as JSON, its pagination in the body." Write the same sentence on the generic overload.
  - **Version.** In `AspNetCore.AsyncPaged.csproj`, set `Version`/`PackageVersion` to `10.1.0` and `AssemblyVersion`/`FileVersion` to `10.1.0.0`.
  - **`README.md`.**
    - **Direct IResult sample:** the lambda takes `IJsonSerializerContext json` and returns `events.ToResult(json)`.
    - **AsyncPagedResult sample:** it uses `httpContext.RequestServices.GetRequiredService<IJsonSerializerContext>()`.
    - **Generic endpoint filter section:** delete the non-existent `WithXAsyncPagedSupport(builder => …)` lines. Keep the strongly-typed one and the generic `WithXAsyncPagedSupport<TBuilder, TResult>()`.
    - **DI Registration section:** the `IJsonSerializerContext` comes from `AddXJsonSerializerOptions()` (Xpandables.AspNetCore.Net), with the source-generated context inserted into its resolver chain for Native AOT.
    - **New "Failures while streaming" section:**
      - before the first flush, the response is 500 and the exception reaches `ResultMiddleware`;
      - after it, the connection is aborted (the client sees a broken response, never a truncated page that looks complete);
      - a request the client aborted is not answered.
- [ ] **Step 4: Run the tests to verify they pass.** Run the Step 2 command, then the full set (Task 0 `LIBS`/`TESTS`). Expected: PASS and 0 warnings.
- [ ] **Step 5: Commit.**

```bash
git add -A AspNetCore.AsyncPaged AspNetCore.AsyncPaged.Tests
git commit -m "AspNetCore.AsyncPaged 10.1.0: a late failure aborts the connection, a non-request cancellation is answered 500; docs corrected"
```

---

### Task 8: AotProbe.Web — a paged endpoint and the unwrapped response metadata under Native AOT

**Files:**
- Modify: `AotProbe.Web/AotProbe.Web.csproj:33-37`
- Modify: `AotProbe.Web/Program.cs`

**Interfaces:**
- Consumes: Task 6 (`WithXResultSupport` metadata) and Task 7 (`WithXAsyncPagedSupport<T>()`).

- [ ] **Step 1: Write the failing probe checks.**
  - Add `<ProjectReference Include="..\AspNetCore.AsyncPaged\AspNetCore.AsyncPaged.csproj" />` to the csproj.
  - In `Program.cs`, add `using Microsoft.AspNetCore.Http.Metadata;`.
  - In `ProbeRoutes.AddRoutes`, map:

```csharp
		app.MapGet("/orders", () => AsyncPagedEnumerableFactory.Create(Orders())).WithXAsyncPagedSupport<Order>();
```

  - Add `private static async IAsyncEnumerable<Order> Orders()` to `ProbeRoutes`. It yields `new Order("Ada")`, awaits `Task.Yield()`, then yields `new Order("Grace")`.
  - Before `await app.StopAsync()`, add:

```csharp
// A paged stream (Xpandables.AspNetCore.AsyncPaged), serialized with the source-generated metadata.
using (HttpResponseMessage paged = await http.GetAsync(new Uri("/orders", UriKind.Relative)).ConfigureAwait(false))
{
	string body = await paged.Content.ReadAsStringAsync().ConfigureAwait(false);
	Expect(paged, HttpStatusCode.OK, "application/json", "paged orders");
	Check(body.Contains("\"Ada\"", StringComparison.Ordinal) && body.Contains("\"Grace\"", StringComparison.Ordinal), $"paged body '{body}'");
}

// The response metadata describes the result's value (WithXResultSupport), not Result<T>.
Endpoint hello = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
	.First(endpoint => endpoint is RouteEndpoint { RoutePattern.RawText: "/hello/{name}" });
Check(hello.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Any(metadata => metadata.StatusCode == 200 && metadata.Type == typeof(string)),
	"hello metadata describes string");
```

- [ ] **Step 2: Run the probe.** `bash $W/aotprobeweb.sh` → Expected:
  - `publish rc=0`;
  - `warnings: 0`;
  - `AotProbe.Web: all checks passed`;
  - `run rc=0`.

  Ledger the outcome:
  - A missing JSON type info (for `Order` pages or the pagination) is a finding. Add the type to `ProbeJsonContext` only if it belongs to the application (`Order`). If it belongs to a library, fix it in that library test-first and ledger it.
  - A warning raised by an Xpandables library is also a finding. Fix it test-first in the owning code and ledger it.
- [ ] **Step 3: Commit.**

```bash
git add -A AotProbe.Web
git commit -m "AotProbe.Web: a paged stream and the unwrapped result metadata under Native AOT"
```

---

### Task 9: Documentation and closing

**Files:**
- `AspNetCore.Net/README.md`
- `AspNetCore.Net/DependencyInjection/ServiceCollectionExtensions.cs` (the `UseXMinimalEndpointRoutes` remarks)
- `BREAKING-CHANGES.md`, `MIGRATION.md`, `CHANGELOG.md`, `System.Net/README.md`
- `docs/superpowers/pending-adjustments.md`
- `docs/superpowers/backlog/2026-10-01-aspnetcore-net-a2.md` (delete)
- The memory file `library-review-program.md`

- [ ] **Step 1: `UseXMinimalEndpointRoutes` remarks.** Add: "The routes are resolved in a scope that is disposed once they are mapped: a route takes singletons in its constructor, and a handler receives its scoped services as parameters, per request — never a scoped service captured from the route."
- [ ] **Step 2: `AspNetCore.Net/README.md`.**
  - Replace the paragraph at lines 97-98 with:
    - the status mapping (403 `UnauthorizedAccessException`, 404 `KeyNotFoundException`, …);
    - a request the client aborted is not answered;
    - any other cancellation is 504 when it wraps a `TimeoutException`, 500 otherwise;
    - the exception message reaches the problem title only in development (the host's `IWebHostEnvironment`; a host without one is production);
    - a `BadHttpRequestException`'s message likewise.
  - **Problem details:** `UseExceptionHandler` with `AddXResultProblemDetails()` answers with the exception's mapped status.
  - **Header writer:** it writes no `WWW-Authenticate`; header values outside visible ASCII are dropped; `Location` is escaped.
  - **Event context:** the 100-character, visible-ASCII identifier rule, and the activity fallback.
  - **`WithXResultSupport`:** it rewrites the response metadata to the value type, and the failure statuses are declared with `Produces4xx…`.
  - **Routes:** the scope note from Step 1.
  - **Optional problem-details service:** the middleware and the filter work without `AddXResultProblemDetails()` (problem details written as JSON).
- [ ] **Step 3: `System.Net/README.md`.**
  - `ValidationResultExtensions.ObjectLevelKey` (`$`).
  - `Exception.ToResult(statusCode, reason)`: the title is `reason` or the status title, and no environment variable is read.
- [ ] **Step 4: BREAKING-CHANGES, MIGRATION and CHANGELOG.**
  - **BREAKING-CHANGES.md:** a section "AspNetCore.Net A2 and AspNetCore.AsyncPaged", one bullet per change:
    - `Exception.ToResult` title (no environment variables; `reason` or the status title — a `Try` failure no longer carries the exception message as title);
    - member-less validation errors under `$`;
    - `ResultHeaderWriter` (no `WWW-Authenticate`, non-ASCII/control values dropped, `Location` escaped, `WriteAsync` no longer async);
    - `EventContextMiddleware` (no longer `Disposable`; identifiers over 100 characters or outside visible ASCII ignored);
    - `ResultProblemDetailsService` (a status alone no longer keeps the supplied problem details);
    - the validation status rule;
    - a non-request cancellation answered 500/504 instead of propagating;
    - `BadHttpRequestException` message only in development;
    - `WithXResultSupport` response metadata;
    - `AsyncPagedResult` aborts the connection on a late failure;
    - AspNetCore.AsyncPaged 10.1.0.
  - **MIGRATION.md:** rows for what a user must act on:
    - relying on `WWW-Authenticate` from a result 401 → configure the authentication handler's challenge (`Results.Challenge()` / the handler's events);
    - reading the `errors` of a member-less validation error → key `$`;
    - an exception message expected in `Result.Title` from `Try`/`ToResult()` → pass `reason`;
    - `using` / `Dispose` on `EventContextMiddleware` → remove.
  - **CHANGELOG.md:** an entry "Xpandables.AspNetCore.Net / Xpandables.AspNetCore.AsyncPaged — A2", listing the fixes. Add a System.Net line for `$` and the title.
- [ ] **Step 5: Pending rows and backlog.**
  - In `pending-adjustments.md`, delete the rows whose Project is `AspNetCore.Net` or `AspNetCore.AsyncPaged`. The AotProbe rows stay.
  - `git rm docs/superpowers/backlog/2026-10-01-aspnetcore-net-a2.md`.
  - In the memory `library-review-program.md`, update the status line: A2 is done on branch `review/aspnetcore-net-a2`, not merged.
- [ ] **Step 6: Green.**
  - Run `bash $W/green.sh` (Task 0 `LIBS`/`TESTS`) → Expected: 0 warnings, all pass.
  - Run `bash $W/aotprobeweb.sh` → Expected: `publish rc=0`, `warnings: 0`, `all checks passed`, `run rc=0`.
- [ ] **Step 7: Commit.**

```bash
git add -A AspNetCore.Net System.Net BREAKING-CHANGES.md MIGRATION.md CHANGELOG.md docs/superpowers
git commit -m "Document the AspNetCore.Net A2 and AspNetCore.AsyncPaged review"
```

---

## After the tasks

- Run one final whole-branch review on Opus, read-only. The reviewer must not run git stash, checkout, switch, reset, clean, restore, commit or add. Give it this plan's Review Focus and the ledger's `Ruling:` lines.
- Fix every finding test-first, minors included.
- Then present the finishing menu. The owner chooses the merge.
