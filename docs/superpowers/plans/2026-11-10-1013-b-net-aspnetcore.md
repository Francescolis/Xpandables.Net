# B. System.Net, System.Validations, AspNetCore.Net, AspNetCore.Mvc Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A `Result` and an exception are written as what they mean: no 200 for a null value, no success for a merged failure, no problem details for a redirect, no 4xx for a server bug, no 499 to a live client, no follow-up validator errors after a failed attribute, JSON names as error keys, environment-gated binder messages in MVC, a clean response before an error, client failures not logged as warnings, a cache that sweeps and expires, password and payload checks that refuse weak input, a state transition that exits nothing when it loses, and a correlation id that is never the trace context.

**Architecture:** System.Net first (the `Result` semantics B1–B3 and the exception map B4), then the ASP.NET Core writers that consume them (B5, B8, B9 in `ResultEndpointFilter`, `ResultMiddleware`, `ResultFailureWriter`, `ResultHeaderWriter`, `ResultLog`, `HttpResultContext`), then validation (B6: the composite validator and the validator generator, then the error keys), MVC (B7), the System.Net cache, cryptography and state fixes (B10–B12), correlation (B13) and the AOT probes. Every task builds and passes alone, in order, on one branch.

**Tech Stack:** .NET 10 (SDK 10.0.403), C# latest, xUnit, ASP.NET Core minimal APIs and MVC, System.Text.Json (`JsonNamingPolicy`), Roslyn incremental generators (netstandard2.0, `System.Generators`), Docker (`mcr.microsoft.com/dotnet/sdk:10.0`).

**Spec:** `docs/superpowers/specs/2026-11-10-xpandables-10.1.3-production-hardening-design.md`, section **B** (B1–B13).

## Global Constraints

- .NET 10, C# latest, SDK 10.0.403. Warnings are errors; every library builds with 0 warnings.
- Native AOT by source generation in every library except Xpandables.EntityFramework and Xpandables.AspNetCore.Mvc: no reflection, no dynamic code, JSON through `JsonTypeInfo` only. Both AOT probes publish without IL/AOT warnings and exit 0; each new feature that an AOT application can call gets a probe exercise.
- First release: no `[Obsolete]`, no compatibility overloads, no migration notes, no history in READMEs or comments. A replaced member is removed.
- Public API: every member XML-documented; the `PublicApi/*.approved.txt` snapshots change only by what a task states.
- Libraries never depend on a host library for a fix (System.* never reference AspNetCore.*).
- Clocks: library code takes time from the injected `TimeProvider`, or from the database where this spec says so; never `DateTime.UtcNow`.
- Tests run in Docker only (the `.superpowers/sdd/release-1012` scripts).
- Every review minor is fixed in the task that raised it.
- Nothing is published: packages are built locally at 10.1.3 for the Kamersoft validation.
- Indentation: tabs; LF line endings for `.cs`; the repository license header (lines 1-16 of `System.Net/Results/Result.cs`) on every new `.cs` file.
- Commit messages end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` (the implementer appends it). Leave `Samples/Social.Api/Properties/` untouched.

## Review Focus

1. **A `Result<T>` built from `null`** — implicitly (`Result<User> r = user;` with `user == null`) it is a 404, never a 200; `Result.Success(null)` throws; but `Try(() => null)` and a JSON `null` body read by System.Rests stay a success without a value (they are not a programmer's success claim). Tests: B.1 `ImplicitConversion_FromNull_IsNotFound`, `Try_FuncReturningNull_IsASuccessWithoutAValue`, the System.Rests suite.
2. **`Result.Success().Merge(failure)`** — the failure, with the failure's title. Test: B.2 `SuccessMergedWithAFailure_IsTheFailure`.
3. **A 302 / 304 / 204 returned by an endpoint** — status and `Location` written, no body, never problem details (a 3xx was a failure, and Kestrel throws on a 204 body). Tests: B.3 `Filter_Redirect_IsAnEmptyBodyWithItsLocation`, `Filter_BodilessStatusWithAValue_IsAnEmptyBody`; B.10 `Filter_Redirect_IsAStatusCodeResult`.
4. **An exception thrown by application code** — `ArgumentException` / `KeyNotFoundException` are 500 without their message, an `IExceptionStatusMapper` wins, a lost append race is 409. Tests: B.4 `Middleware_UnmappedArgumentException_IsA500WithoutItsMessage`, `Middleware_MappedException_AnswersTheMappedStatus`, `Middleware_EventStreamConcurrency_IsAConflict`.
5. **A request whose `[Required]` attribute fails and that has a custom validator** — the custom validator does not run (it would dereference the missing member, or add a cascade of errors) unless marked `[RunsAfterFailedAttributes]`, sequentially and in parallel. Tests: B.8 `CustomValidator_DoesNotRun_WhenTheAttributesFailed`, `Parallel_CustomValidator_DoesNotRun_WhenTheAttributesFailed`.

**Branch:** `feat/1013-b-net-aspnetcore`

**Depends on:** none. (B4 precedes C11 and the status expectations of A5: this section merges before C and A.)

## File map

| File | Responsibility |
|---|---|
| `System.Net/Results/Result.cs` | implicit conversion of `null` (B1); `Merge` status rule (B2); `IsFailure` doc (B3) |
| `System.Net/Results/ResultMethods.cs` | `Success<TValue>` refuses `null`, new `NotFound<TValue>()`, `NoContent<TValue>()` without value (B1) |
| `System.Net/Results/ResultExtensions.cs` | `Try` / `TryAsync` with a `null` value (B1); `ToResult` of validation results with a naming policy (B6) |
| `System.Net/Results/ResultException.cs` | docs: a failure is 4xx/5xx (B3) |
| `System.Net/HttpStatusCodeExtensions.cs` | `IsFailure` = 4xx/5xx, `EnsureFailure` (B3); `GetException` round trip (B4) |
| `System.Net/ExceptionExtensions.cs` | the exception map (B4) |
| `System.Net/IExceptionStatusMapper.cs` (new) | the application's exception mapping (B4) |
| `System.Net/Collections/ValidationResultExtensions.cs` | JSON-name keys (B6) |
| `System.Net/MemoryAwareCache.cs`, `System.Net/WeakCacheEntry.cs` | default sweep, expiry on read, one factory run per key, caller's clock (B10) |
| `System.Net/TextCryptography.cs`, `System.Net/TextGenerator.cs` | password and payload checks, ASCII alphabet (B11) |
| `System.Net/States/StateContext.cs` | swap before exit, the context's clock (B12) |
| `System.Rests/IRestRequest.cs` | a `null` body stays a success without value (B1 caller) |
| `System.Rests/RestClient.cs` | a client-side `TimeoutException` stays 408 (B4 caller) |
| `System.Validations/AttributeValidator.cs` (new) | base of the generated attribute validators (B6) |
| `System.Validations/RunsAfterFailedAttributesAttribute.cs` (new) | the opt-in mark (B6) |
| `System.Validations/CompositeValidator.cs` | skips custom validators after a failed attribute validator (B6) |
| `System.Validations/GeneratedValidation.cs` | `Rename` for `[JsonPropertyName]` members (B6) |
| `System.Generators/ValidatorGenerator.Model.cs`, `.Parser.cs`, `.Emitter.cs` | base class, `RunsAfterFailure` override, JSON member names (B6) |
| `AspNetCore.Net/Http/HttpResultContext.cs` | mapper first, 409 race, 499 rule, naming policy, validation exceptions (B4, B5, B6) |
| `AspNetCore.Net/Http/ResultEndpointFilter.cs` | `IsFailure`, bodiless statuses, 499 correction, logging call (B3, B5, B8, B9) |
| `AspNetCore.Net/Http/ResultHeaderWriter.cs` | `Location` for 201/3xx, `CarriesBody` (B3, B8) |
| `AspNetCore.Net/Http/ResultFailureWriter.cs` | clears the response, no body for a non-failure (B4, B8) |
| `AspNetCore.Net/Http/ResultMiddleware.cs` | logging through `ResultLog.Failure` (B9) |
| `AspNetCore.Net/Http/ResultLog.cs` | 4xx Information, 5xx Error (B9) |
| `AspNetCore.Net/Http/ResultEndpointValidator.cs` | naming policy for keys (B6) |
| `AspNetCore.Net/Behaviors/DataUnitOfWorkBehavior.cs` | commits a non-failure (B3 caller) |
| `AspNetCore.Net/EventContextMiddleware.cs`, `AspNetCore.Net/EventContextOptions.cs` | correlation default and fallback (B13) |
| `AspNetCore.Mvc/MvcResultExtensions.cs`, `AspNetCore.Mvc/ControllerResultMvcOptions.cs`, `AspNetCore.Mvc/Filters/ControllerResultValidationFilterAttribute.cs`, `AspNetCore.Mvc/Filters/ControllerResultFilter.cs` | binder gating, the result's status wins, 3xx/204, 499 (B7; MVC side of B3, B5, B8) |
| `AotProbe/Program.cs`, `AotProbe.Web/Program.cs` | probe exercises (B3, B4, B6) |
| `System.Net/README.md`, `RESULT_PATTERN.md`, `AspNetCore.Net/README.md`, `AspNetCore.Mvc/README.md`, `System.Validations/README.md` | documentation of the behaviour |
| `System.Validations.Tests/PublicApi/Xpandables.Validations.approved.txt`, `AspNetCore.Mvc.Tests/PublicApi/Xpandables.AspNetCore.Mvc.approved.txt` | snapshots (B6, B7) |
| tests | `System.Net.Tests`, `System.Rests.Tests`, `System.Handlers.Tests`, `System.Validations.Tests`, `System.Generators.Tests`, `AspNetCore.Net.Tests`, `AspNetCore.Mvc.Tests`, `Samples/Social.Api.Tests/AccountTests.cs` |

Docker command used by every task (`green.sh` builds the libraries with 0 warnings, then runs the tests):

```bash
LIBS="<lib.csproj …>" TESTS="<tests.csproj …>" bash .superpowers/sdd/release-1012/green.sh "<optional filter>"
```

Line numbers are those of master `62a4405f`. A task that edits a file an earlier task of this plan already changed locates its fragment by the quoted text, not by the number.

---

### Task B.1: A null value is never a success (B1)

**Files:**
- Modify: `System.Net/Results/Result.cs:375-378` (implicit operator)
- Modify: `System.Net/Results/ResultMethods.cs:33-42` (`Success<TValue>`), `:68-75` (`NoContent<TValue>`), after `:141` (new `NotFound<TValue>()`)
- Modify: `System.Net/Results/ResultExtensions.cs:196` (`Try<TResult>`), `:279-280` (`TryCoreAsync<TValue>`)
- Modify: `System.Rests/IRestRequest.cs:59`, `:90-93` (callers that pass a possibly null value)
- Modify tests: `System.Net.Tests/ResultMethodsTests.cs:35-42` (delete), `System.Net.Tests/ResultTests.cs:45-52` (delete), `System.Net.Tests/NetEdgeCaseTests.cs:127`
- Create: `System.Net.Tests/ResultNullTests.cs`
- Modify docs: `System.Net/README.md:268,313-319`, `RESULT_PATTERN.md:69,120,219`

**Interfaces:**
- Produces: `public static Result<TValue> Success<TValue>(TValue value, HttpStatusCode statusCode = HttpStatusCode.OK)` — throws `ArgumentNullException` for `null`.
- Produces: `public static Result<TValue> NotFound<TValue>()` — 404, no error, no value.
- Produces: `public static Result<TValue> NoContent<TValue>()` — 204, no value (`GetObjectValue()` is `null`, `TryGetValue` is `false`).
- Produces: `public static implicit operator Result<TValue>(TValue? value)` — `null` → `Result.NotFound<TValue>()`, else `Result.Success(value)`.

- [ ] **Step 1: Write the failing tests** — create `System.Net.Tests/ResultNullTests.cs` (license header, then):

```csharp
using System.Net;
using System.Results;

namespace System.Tests;

/// <summary>B1: a null value is never a 200 success.</summary>
public sealed class ResultNullTests
{
	[Fact] // defect: the implicit conversion turned null into a 200 success
	public void ImplicitConversion_FromNull_IsNotFound()
	{
		Result<string> result = (string?)null;

		Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
		Assert.True(result.IsFailure);
		Assert.False(result.TryGetValue<string>(out _));
	}

	[Fact]
	public void ImplicitConversion_FromAValue_IsASuccessCarryingIt()
	{
		Result<string> result = "hello";

		Assert.Equal(HttpStatusCode.OK, result.StatusCode);
		Assert.Equal("hello", result.Value);
	}

	[Fact]
	public void Success_NullReference_Throws() =>
		Assert.Throws<ArgumentNullException>(() => Result.Success<string>(null!));

	[Fact]
	public void Success_NullNullable_Throws() =>
		Assert.Throws<ArgumentNullException>(() => Result.Success<int?>(null));

	[Fact]
	public void Success_DefaultValueType_IsASuccessCarryingIt()
	{
		Result<int> result = Result.Success(0);

		Assert.True(result.TryGetValue(out int value));
		Assert.Equal(0, value);
	}

	[Fact] // defect: NoContent<int>() carried a boxed 0, written as a body on a 204
	public void NoContent_CarriesNoValue()
	{
		Result<int> result = Result.NoContent<int>();

		Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
		Assert.Null(result.GetObjectValue());
		Assert.False(result.TryGetValue<int>(out _));
	}

	[Fact]
	public void NotFound_WithoutAnError_IsA404CarryingNoValue()
	{
		Result<string> result = Result.NotFound<string>();

		Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
		Assert.False(result.HasErrors);
		Assert.Null(result.GetObjectValue());
	}

	[Fact] // Try wraps any function: a null return is a success without a value, not an ArgumentNullException turned into a failure
	public void Try_FuncReturningNull_IsASuccessWithoutAValue()
	{
		Func<string?> func = static () => null;

		Result<string?> result = func.Try();

		Assert.Equal(HttpStatusCode.OK, result.StatusCode);
		Assert.Null(result.GetObjectValue());
		Assert.Null(result.Exception);
	}

	[Fact]
	public async Task TryAsync_TaskReturningNull_IsASuccessWithoutAValue()
	{
		Result<string?> result = await Task.FromResult<string?>(null).TryAsync();

		Assert.Equal(HttpStatusCode.OK, result.StatusCode);
		Assert.Null(result.Exception);
	}
}
```

- [ ] **Step 2: Run, expect failure**

`LIBS="System.Net/System.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~ResultNullTests"` → FAIL: `error CS7036` (`Result.NotFound<TValue>(string, string)` requires `key` and `message`).

- [ ] **Step 3: Implement**

`System.Net/Results/ResultMethods.cs`, replace lines 33-42 (doc and `Success<TValue>`):

```csharp
	/// <summary>
	/// Creates a successful <see cref="Result{TValue}"/> carrying the specified value.
	/// </summary>
	/// <param name="value">The value of the successful result. Cannot be <see langword="null"/>: a success without a
	/// value is <see cref="NoContent{TValue}"/>, a missing value <see cref="NotFound{TValue}()"/>.</param>
	/// <param name="statusCode">The HTTP status code to associate with the successful result. Defaults to OK (200) if not specified.</param>
	/// <remarks>You can further customize the result using the builder methods.</remarks>
	/// <typeparam name="TValue">The type of the value to include in the result.</typeparam>
	/// <returns>An <see cref="Result{TValue}"/> representing a successful operation containing the specified
	/// value.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
	public static Result<TValue> Success<TValue>(TValue value, HttpStatusCode statusCode = HttpStatusCode.OK)
	{
		ArgumentNullException.ThrowIfNull(value);
		return new() { StatusCode = statusCode, Value = value };
	}
```

Replace lines 73-75 (the `<typeparam>`, `<returns>` and body of `NoContent<TValue>`):

```csharp
	/// <typeparam name="TValue">The type of the result associated with the operation. The result carries no value.</typeparam>
	/// <returns>An <see cref="Result{TValue}"/> representing a successful result with no content and no value.</returns>
	public static Result<TValue> NoContent<TValue>() => new() { StatusCode = HttpStatusCode.NoContent };
```

Insert after line 141 (the closing brace of `NotFound<TValue>(string key, string message)`):

```csharp

	/// <summary>
	/// Creates a failure result indicating that the requested resource was not found, without an error entry.
	/// </summary>
	/// <remarks>What a <see langword="null"/> value converts to implicitly (see <see cref="Result{TValue}"/>). You can
	/// further customize the result using the builder methods.</remarks>
	/// <typeparam name="TValue">The type of the result value associated with the result.</typeparam>
	/// <returns>An <see cref="Result{TValue}"/> with the 404 status code and no value.</returns>
	public static Result<TValue> NotFound<TValue>() => new() { StatusCode = HttpStatusCode.NotFound };
```

`System.Net/Results/Result.cs`, replace lines 375-378:

```csharp
	/// <summary>Implicitly wraps a value into a result: a success (200) carrying it, or, for <see langword="null"/>, a
	/// not-found failure (404, <see cref="Result.NotFound{TValue}()"/>).</summary>
	[SuppressMessage("Design", "CA2225", Justification = "Use Result.Success(value) or Result.NotFound<TValue>() as the named alternatives.")]
	public static implicit operator Result<TValue>(TValue? value) =>
		value is null ? Result.NotFound<TValue>() : Result.Success(value);
```

`System.Net/Results/ResultExtensions.cs`, in `Try<TResult>` replace line 196 `return Result.Success(func());` with:

```csharp
			// A null return is a success without a value: Result.Success refuses null.
			TResult value = func();
			return value is null ? new Result<TResult>() : Result.Success(value);
```

and in `TryCoreAsync<TValue>` replace lines 279-280:

```csharp
			TValue result = await task.ConfigureAwait(false);
			return result is null ? new Result<TValue>() : Result.Success(result);
```

`System.Rests/IRestRequest.cs`, replace line 59:

```csharp
	internal Result ToSuccess(object? value, HttpStatusCode statusCode) =>
		value is null ? new Result<object> { StatusCode = statusCode } : Result.Success(value, statusCode);
```

and replace lines 90-93 (`if (value is null) { return Result.Success<TResult>(default, statusCode); }`):

```csharp
		if (value is null)
		{
			// A JSON null body: a success without a value (Result.Success refuses null).
			return new Result<TResult> { StatusCode = statusCode };
		}
```

Tests: delete `Success_Typed_NullValue_ReturnsOkWithDefault` (`System.Net.Tests/ResultMethodsTests.cs:35-42`) and `ImplicitOperator_FromNullValue_ReturnsSuccessWithDefault` (`System.Net.Tests/ResultTests.cs:45-52`), both replaced by `ResultNullTests`. In `System.Net.Tests/NetEdgeCaseTests.cs:127` replace `Result<string> typed = Result.Success<string>(null);` with `Result<string> typed = Result.NoContent<string>();`.

- [ ] **Step 4: Run to green**

`LIBS="System.Net/System.Net.csproj System.Rests/System.Rests.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj System.Rests.Tests/System.Rests.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings.

- [ ] **Step 5: Docs**

- `System.Net/README.md:268`: `// A success may carry no value (NoContent, Accepted, Success(null)): Value is read as maybe null` → `// A success may carry no value (NoContent, Accepted): Value is read as maybe null`.
- `System.Net/README.md:313-319` (the "### Implicit Conversion" paragraph and its example) becomes:

````markdown
### Implicit Conversion

A value converts implicitly to a `Result<TValue>`: a value is a success carrying it (`Result.Success(value)`), `null`
is a 404 failure without a value (`Result.NotFound<TValue>()`). `Result.Success(value)` throws `ArgumentNullException`
for `null`; a success without a value is `Result.NoContent<TValue>()`, which carries none.

```csharp
Result<User> result = new User { Id = 1, Name = "Alice" };   // 200
Result<User> missing = repository.Find(42);                  // 404 when Find returns null
```
````

- `RESULT_PATTERN.md:69`: `// Result.Success(value)` → `// a value: Result.Success(value); null: Result.NotFound<TValue>()`; `:120` `// Using implicit conversion (a value is a success)` → `// Using implicit conversion (a value is a success, null a 404)`; `:219` `(NoContent, Accepted, Success(null))` → `(NoContent, Accepted)`.

- [ ] **Step 6: Commit**

```bash
git add System.Net System.Net.Tests System.Rests/IRestRequest.cs RESULT_PATTERN.md
git commit -m "System.Net: a null value converts to a 404, Result.Success refuses null, NoContent<T> carries no value; Try and System.Rests keep a null as a success without value"
```

---

### Task B.2: A merged failure wins (B2)

**Files:**
- Modify: `System.Net/Results/Result.cs:220-221` (`Merge(Result)` remarks), `:235-238` (`Merge(Result, MergeStrategy)` remarks), `:251-259` (the new result)
- Modify tests: `System.Net.Tests/ResultTests.cs:508` (`Merge_CombinesTwoResults`)
- Create: `System.Net.Tests/ResultMergeTests.cs`
- Modify docs: `System.Net/README.md:397-399`, `RESULT_PATTERN.md:431-432,446`
- Pinned, unchanged: `AspNetCore.Net/Http/ResultEndpointValidator.cs:153-193` (`Combine` picks its own status owner, "the first status other than 400", and takes only the collections and exception of `Merge`) — pinned by `AspNetCoreCorrectnessTests.Validator_SeveralFailures_TheFirstSpecificStatusWins` (`AspNetCore.Net.Tests/AspNetCoreCorrectnessTests.cs:50-68`), run in Step 4.

**Interfaces:**
- Produces: `Result Merge(Result other, MergeStrategy strategy)` — status: the receiver's, unless `other` is a failure and the receiver is not, or both fail and `other.StatusCode` is greater. Title/detail: those of the result whose status is kept; when both statuses are equal, `other`'s non-empty ones first (as before).

- [ ] **Step 1: Write the failing tests** — `System.Net.Tests/ResultMergeTests.cs` (license header, then):

```csharp
using System.Net;
using System.Results;

namespace System.Tests;

/// <summary>B2: the failure wins a merge, then the higher failure.</summary>
public sealed class ResultMergeTests
{
	[Fact] // defect: Success().Merge(failure) kept the receiver's 200
	public void SuccessMergedWithAFailure_IsTheFailure()
	{
		Result merged = Result.Success().Merge(Result.Conflict("email", "taken").WithTitle("Taken"));

		Assert.Equal(HttpStatusCode.Conflict, merged.StatusCode);
		Assert.True(merged.IsFailure);
		Assert.Equal("Taken", merged.Title);
		Assert.True(merged.Errors.ContainsKey("email"));
	}

	[Theory]
	[InlineData(HttpStatusCode.BadRequest, HttpStatusCode.Conflict, HttpStatusCode.Conflict)]
	[InlineData(HttpStatusCode.Conflict, HttpStatusCode.BadRequest, HttpStatusCode.Conflict)]
	[InlineData(HttpStatusCode.InternalServerError, HttpStatusCode.NotFound, HttpStatusCode.InternalServerError)]
	[InlineData(HttpStatusCode.NotFound, HttpStatusCode.OK, HttpStatusCode.NotFound)]
	[InlineData(HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.Created)]
	[InlineData(HttpStatusCode.OK, HttpStatusCode.Found, HttpStatusCode.OK)]
	public void Status_TheFailureWins_ThenTheHigherFailure(HttpStatusCode receiver, HttpStatusCode other, HttpStatusCode expected) =>
		Assert.Equal(expected, new Result { StatusCode = receiver }.Merge(new Result { StatusCode = other }).StatusCode);

	[Fact]
	public void TitleAndDetail_FollowTheStatusKept()
	{
		Result receiver = Result.Failure(HttpStatusCode.Conflict).WithTitle("Conflict title").WithDetail("Conflict detail");
		Result other = Result.Failure(HttpStatusCode.BadRequest).WithTitle("Bad title").WithDetail("Bad detail");

		Result merged = receiver.Merge(other);

		Assert.Equal("Conflict title", merged.Title);
		Assert.Equal("Conflict detail", merged.Detail);
	}

	[Fact] // a title describes its status: the 400's title is not put on the 409 that wins
	public void WinningFailureWithoutTitle_DoesNotTakeTheOthersTitle()
	{
		Result merged = Result.Failure(HttpStatusCode.BadRequest).WithTitle("Bad title")
			.Merge(Result.Failure(HttpStatusCode.Conflict));

		Assert.Equal(HttpStatusCode.Conflict, merged.StatusCode);
		Assert.Null(merged.Title);
	}

	[Fact]
	public void SameStatus_TheOthersNonEmptyTitleWins()
	{
		Result merged = Result.Failure().WithTitle("first").Merge(Result.Failure().WithTitle("second"));

		Assert.Equal("second", merged.Title);
	}
}
```

- [ ] **Step 2: Run, expect failure**

`LIBS="System.Net/System.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~ResultMergeTests"` → FAIL: `SuccessMergedWithAFailure_IsTheFailure` (expected Conflict, actual OK), `Status_TheFailureWins_ThenTheHigherFailure` rows 1, 4, and `WinningFailureWithoutTitle_DoesNotTakeTheOthersTitle`.

- [ ] **Step 3: Implement** — `System.Net/Results/Result.cs`.

Replace the `<remarks>` of `Merge(Result other)` (lines 220-221):

```csharp
	/// <remarks>The status kept is the receiver's, unless <paramref name="other"/> is a failure and the receiver is not,
	/// or both fail and <paramref name="other"/> has the greater status: the failure wins, then the higher failure. The
	/// title and detail come with the status kept (when both results have it, the non-empty ones of
	/// <paramref name="other"/> first). Errors, headers, extensions, and exception information from both Results are
	/// combined; the location and value are the receiver's.</remarks>
```

Replace the second `<para>` of `Merge(Result other, MergeStrategy strategy)` (lines 235-238):

```csharp
	/// <para>
	/// The status, title and detail are chosen as by <see cref="Merge(Result)"/>. Exception information from both
	/// Results is combined. The merge strategy applies only to errors, headers, and extensions collections.
	/// </para>
```

Replace lines 251-259 (`Result result = new() { … };`):

```csharp
		// The failure wins, then the higher failure; on equal footing the receiver's status is kept. The title and detail
		// come with the status kept: from the result that holds it, the other's non-empty ones first when both hold it.
		bool otherWins = other.IsFailure && (!IsFailure || other.StatusCode > StatusCode);
		bool sameStatus = other.StatusCode == StatusCode;
		Result owner = otherWins ? other : this;

		Result result = new()
		{
			StatusCode = owner.StatusCode,
			Title = sameStatus && !string.IsNullOrEmpty(other.Title) ? other.Title : owner.Title,
			Detail = sameStatus && !string.IsNullOrEmpty(other.Detail) ? other.Detail : owner.Detail,
			Location = Location,
			Value = Value,
			Exception = Exception,
		};
```

In `System.Net.Tests/ResultTests.cs:508` (`Merge_CombinesTwoResults`) replace `Assert.Equal(r1.StatusCode, merged.StatusCode);` with `Assert.Equal(HttpStatusCode.Conflict, merged.StatusCode);`.

- [ ] **Step 4: Run to green**

`LIBS="System.Net/System.Net.csproj AspNetCore.Net/AspNetCore.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS (the endpoint validator's `Validator_SeveralFailures_TheFirstSpecificStatusWins` unchanged and green).

- [ ] **Step 5: Docs**

- `System.Net/README.md:397-399` becomes: "`Merge` returns a new `Result`; neither operand is modified. The status is the first result's, unless the second is a failure and the first is not, or both fail and the second's status is greater: the failure wins, then the higher failure. The title and detail come with the status kept (when both results have it, the second's non-empty ones first); the location and value are the first result's. Errors, headers and extensions are combined according to a `MergeStrategy`, and exceptions are combined."
- `RESULT_PATTERN.md:431-432` (`- Keeps the status code, location and value of the current result` / ``- Adopts non-empty Title/Detail from `other` ``) become ``- Keeps the failure's status: the current one, unless `other` fails and the current does not, or both fail and `other`'s is greater`` / ``- Title/Detail come with the status kept (`other`'s non-empty ones when both have the same status); location and value are the current result's``; `:446` `// - StatusCode: BadRequest (from baseResult)` → `// - StatusCode: Conflict (the higher failure, from additionalResult)`.

- [ ] **Step 6: Commit**

```bash
git add System.Net System.Net.Tests RESULT_PATTERN.md
git commit -m "System.Net: Merge keeps the failure, then the higher failure; title and detail follow the status kept"
```

---

### Task B.3: 1xx–3xx are not failures; a redirect, a 204 and a 304 have no body (B3, B8)

**Files:**
- Modify: `System.Net/HttpStatusCodeExtensions.cs:42-46` (`IsFailure`), `:289-299` (`EnsureFailure`)
- Modify: `System.Net/Results/Result.cs:78-81` (`IsFailure` doc)
- Modify: `System.Net/Results/ResultException.cs:36-40, 54-55, 74-75` (docs)
- Modify: `AspNetCore.Net/Http/ResultHeaderWriter.cs:32-34` (remarks), `:61-78`, new member after `:107`
- Modify: `AspNetCore.Net/Http/ResultEndpointFilter.cs:26-28` (remarks), `:82`, `:111`
- Modify: `AspNetCore.Net/Behaviors/DataUnitOfWorkBehavior.cs:60` (caller: a 3xx commits)
- Modify tests: `AspNetCore.Net.Tests/ResultHeaderWriterTests.cs:76,118,128`, `AspNetCore.Net.Tests/ResultFilterPassTests.cs:51`, `AspNetCore.Net.Tests/DataUnitOfWorkBehaviorTests.cs` (before line 121)
- Create: `System.Net.Tests/StatusClassTests.cs`, `AspNetCore.Net.Tests/ResultHardeningTests.cs`
- Modify docs: `System.Net/README.md:200,589,595`, `RESULT_PATTERN.md:34,267`, `AspNetCore.Net/README.md:177-178,201-202`
- Pinned, unchanged: `System.Handlers/CachingBehavior.cs:46` (caches a 2xx only: a 3xx is still not cached).

**Interfaces:**
- Produces: `HttpStatusCode.IsFailure` — `(int)code is >= 400 and <= 599`; `Result.IsFailure` follows.
- Produces: `HttpStatusCode.EnsureFailure()` — throws unless `IsFailure` (a 3xx throws); the `ResultException` constructors therefore refuse a 3xx.
- Produces: `internal static bool ResultHeaderWriter.CarriesBody(Result result)` — `result.IsSuccess && result.StatusCode != HttpStatusCode.NoContent` (used by B.10).
- Produces: `AspNetCore.Net.Tests/ResultHardeningTests` with the helpers `Context(Action<IServiceCollection>? configure = null, string environment = "Production")`, `FilterAsync(HttpContext, Func<HttpContext, object?>)`, `MiddlewareAsync(HttpContext, RequestDelegate)`, `BodyAsync(HttpContext)` (used by B.4–B.9).

- [ ] **Step 1: Write the failing tests**

`System.Net.Tests/StatusClassTests.cs` (license header, then):

```csharp
using System.Net;
using System.Results;

namespace System.Tests;

/// <summary>B3: a failure is a 4xx or a 5xx; 1xx to 3xx are not.</summary>
public sealed class StatusClassTests
{
	[Theory] // defect: a 3xx was a failure
	[InlineData(100, false)]
	[InlineData(200, false)]
	[InlineData(204, false)]
	[InlineData(302, false)]
	[InlineData(304, false)]
	[InlineData(399, false)]
	[InlineData(400, true)]
	[InlineData(404, true)]
	[InlineData(499, true)]
	[InlineData(500, true)]
	[InlineData(599, true)]
	public void IsFailure_Is4xxAnd5xx(int status, bool failure)
	{
		Assert.Equal(failure, ((HttpStatusCode)status).IsFailure);
		Assert.Equal(failure, new Result { StatusCode = (HttpStatusCode)status }.IsFailure);
	}

	[Fact]
	public void EnsureFailure_Redirect_Throws() =>
		Assert.Throws<InvalidOperationException>(() => HttpStatusCode.Found.EnsureFailure());

	[Fact]
	public void EnsureSuccess_Redirect_DoesNotThrow() => HttpStatusCode.Found.EnsureSuccess();

	[Fact]
	public void ResultException_OfARedirect_Throws() =>
		Assert.Throws<InvalidOperationException>(() => new ResultException(Result.Success(HttpStatusCode.Found)));
}
```

`AspNetCore.Net.Tests/ResultHardeningTests.cs` (license header, then; later tasks append members to this class, before its closing brace, and add the usings they name):

```csharp
namespace AspNetCore.Net.Tests;

using System.Net;
using System.Results;
using System.Text;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Section B of 10.1.3: what the endpoint filter, the middleware and the writers answer.</summary>
public sealed class ResultHardeningTests
{
	private static DefaultHttpContext Context(Action<IServiceCollection>? configure = null, string environment = "Production")
	{
		ServiceCollection services = new();
		services.AddLogging();
		services.AddProblemDetails();
		services.AddSingleton<IWebHostEnvironment>(new AspNetCoreCorrectnessTests.TestEnvironment(environment));
		configure?.Invoke(services);

		DefaultHttpContext context = new() { RequestServices = services.BuildServiceProvider() };
		context.Response.Body = new MemoryStream();
		return context;
	}

	private static Task<object?> FilterAsync(HttpContext context, Func<HttpContext, object?> endpoint) =>
		new ResultEndpointFilter(NullLoggerFactory.Instance)
			.InvokeAsync(new DefaultEndpointFilterInvocationContext(context), invocation => ValueTask.FromResult(endpoint(invocation.HttpContext)))
			.AsTask();

	private static Task MiddlewareAsync(HttpContext context, RequestDelegate next) =>
		new ResultMiddleware(NullLoggerFactory.Instance).InvokeAsync(context, next);

	private static async Task<string> BodyAsync(HttpContext context)
	{
		context.Response.Body.Position = 0;
		using StreamReader reader = new(context.Response.Body, Encoding.UTF8, leaveOpen: true);
		return await reader.ReadToEndAsync();
	}

	[Fact] // defect: a 3xx was written as problem details, without its Location
	public async Task Filter_Redirect_IsAnEmptyBodyWithItsLocation()
	{
		DefaultHttpContext context = Context();

		object? returned = await FilterAsync(context, _ => Result.Success(HttpStatusCode.Found).WithLocation(new Uri("/orders/42", UriKind.Relative)));

		Assert.Same(Results.Empty, returned);
		Assert.Equal(StatusCodes.Status302Found, context.Response.StatusCode);
		Assert.Equal("/orders/42", context.Response.Headers.Location);
		Assert.Null(context.Response.ContentType);
		Assert.Equal(string.Empty, await BodyAsync(context));
	}

	[Theory] // a 204 and a 304 never carry a body, even when the result holds a value
	[InlineData(HttpStatusCode.NoContent)]
	[InlineData(HttpStatusCode.NotModified)]
	public async Task Filter_BodilessStatusWithAValue_IsAnEmptyBody(HttpStatusCode status)
	{
		DefaultHttpContext context = Context();

		object? returned = await FilterAsync(context, _ => Result.Success("ignored", status));

		Assert.Same(Results.Empty, returned);
		Assert.Equal((int)status, context.Response.StatusCode);
		Assert.Null(context.Response.ContentType);
	}

	[Theory] // Location is written for a 201 and a redirect only
	[InlineData(HttpStatusCode.Created, true)]
	[InlineData(HttpStatusCode.MovedPermanently, true)]
	[InlineData(HttpStatusCode.OK, false)]
	[InlineData(HttpStatusCode.Accepted, false)]
	public async Task HeaderWriter_Location_OnlyFor201And3xx(HttpStatusCode status, bool written)
	{
		DefaultHttpContext context = Context();

		await new ResultHeaderWriter().WriteAsync(context, Result.Success(status).WithLocation(new Uri("/x", UriKind.Relative)));

		Assert.Equal(written, context.Response.Headers.Location.Count == 1);
	}
}
```

Insert in `AspNetCore.Net.Tests/DataUnitOfWorkBehaviorTests.cs` before `private sealed class TestRequest` (line 121):

```csharp
    [Fact] // B3: a redirect is not a failure, the unit of work commits
    public async Task HandleAsync_CommitsTransaction_OnARedirectResult()
    {
        var transaction = new TestTransaction();
        var sut = new DataUnitOfWorkBehavior<ResultRequest, Result>(new TestUnitOfWork(transaction));

        _ = await sut.HandleAsync(new ResultRequest(), () => new ValueTask<Result>(Result.Success(System.Net.HttpStatusCode.SeeOther)), CancellationToken.None);

        Assert.True(transaction.Committed);
    }

    [Fact]
    public async Task HandleAsync_DoesNotCommit_OnAFailureResult()
    {
        var transaction = new TestTransaction();
        var sut = new DataUnitOfWorkBehavior<ResultRequest, Result>(new TestUnitOfWork(transaction));

        _ = await sut.HandleAsync(new ResultRequest(), () => new ValueTask<Result>(Result.Failure()), CancellationToken.None);

        Assert.False(transaction.Committed);
    }

    private sealed class ResultRequest : IRequest<Result>, IRequiresDataUnitOfWork;

```

- [ ] **Step 2: Run, expect failure**

`LIBS="System.Net/System.Net.csproj AspNetCore.Net/AspNetCore.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~StatusClassTests|FullyQualifiedName~ResultHardeningTests|FullyQualifiedName~DataUnitOfWorkBehaviorTests"` → FAIL: `IsFailure_Is4xxAnd5xx` (302, 304, 399), `EnsureFailure_Redirect_Throws`, `ResultException_OfARedirect_Throws`, `Filter_Redirect_IsAnEmptyBodyWithItsLocation` (a problem body, no Location), `Filter_BodilessStatusWithAValue_IsAnEmptyBody` (204 returns "ignored"; 304 is problem details), `HeaderWriter_Location_OnlyFor201And3xx` (200/202 written, 301 not), `HandleAsync_CommitsTransaction_OnARedirectResult`.

- [ ] **Step 3: Implement**

`System.Net/HttpStatusCodeExtensions.cs`, replace lines 42-46:

```csharp
		/// <summary>
		/// Determines whether the current status code represents a failure: a client error (4xx) or a server error (5xx).
		/// </summary>
		/// <returns><see langword="true"/> if the status code is in the range 400-599; otherwise (1xx, 2xx, 3xx),
		/// <see langword="false"/>.</returns>
		public bool IsFailure => (int)statusCode is >= 400 and <= 599;
```

Replace lines 289-299 (`EnsureFailure`):

```csharp
		/// <summary>
		/// Throws an exception unless the HTTP status code represents a failure (4xx or 5xx).
		/// </summary>
		/// <exception cref="InvalidOperationException">Thrown if the HTTP status code is 1xx, 2xx or 3xx.</exception>
		public void EnsureFailure()
		{
			if (!statusCode.IsFailure)
			{
				throw new InvalidOperationException($"The HTTP status code '{statusCode}' does not indicate a failure.");
			}
		}
```

`System.Net/Results/Result.cs:79` (`IsFailure` summary text) → `/// Indicates whether the operation failed: a client error (4xx) or a server error (5xx). A redirect (3xx) is not a failure.`

`System.Net/Results/ResultException.cs`: the first constructor's `<param name="result">` (lines 36-37) ends "…Must not be null and must represent a failure status (4xx or 5xx)."; the three `<exception cref="InvalidOperationException">` texts (lines 39-40, 54-55, 74-75) become `/// <exception cref="InvalidOperationException">Thrown if <paramref name="result"/> is not a failure (4xx or 5xx).</exception>`.

`AspNetCore.Net/Http/ResultHeaderWriter.cs`, remarks lines 32-34 become:

```csharp
/// <remarks>Writes the status, the content type of a response with a body (a 2xx other than 204), the location of a 201 or a
/// redirect, and the result's headers; a header whose name is not a token, or whose value is not visible ASCII (space and
/// tab allowed), is dropped. It writes no authentication challenge: that is the authentication handler's (a 401 from a
/// result carries none).</remarks>
```

Replace lines 61-78:

```csharp
		// Only for a response with a body, and only as the endpoint declares it for this status. A failure's body is problem
		// details, whose writer sets its own content type; a 204, a redirect and a 304 have none. The declared type is the
		// one for this status, so a success never goes out as application/problem+json.
		if (CarriesBody(result) && result.GetObjectValue() is { } value)
		{
			string? declared = context.GetContentType();

			// A string is written as is, never serialized, in UTF-8: a declared JSON type would mislabel it, the
			// Request Delegate Generator sets no content type for it, and a text type without charset would be read
			// as ASCII or windows-1252 by clients.
			context.Response.ContentType ??= value is string ? TextContentType(declared) : declared;
		}

		// A 201 locates what it created, a redirect where to go: no other status carries a location.
		if ((result.StatusCode == HttpStatusCode.Created || result.StatusCode.IsRedirect) && result.Location is { } location)
		{
			context.Response.Headers.Location = ToHeaderValue(location);
		}
```

Insert after `TextContentType` (after line 107):

```csharp

	/// <summary>Whether <paramref name="result"/> is answered with a body: a success (2xx) other than 204. A failure's body
	/// is its problem details; a redirect (a 304 included) and a 1xx have none.</summary>
	/// <remarks>Shared with the MVC result filter (Xpandables.AspNetCore.Mvc).</remarks>
	internal static bool CarriesBody(Result result) => result.IsSuccess && result.StatusCode != HttpStatusCode.NoContent;
```

`AspNetCore.Net/Http/ResultEndpointFilter.cs`: class remarks (lines 26-28) become:

```csharp
/// <remarks>A failure (4xx, 5xx) is written as problem details and <see cref="Results.Empty"/> is returned; any other result
/// has its status, location and headers written, then its value is returned when its status carries a body (a 2xx other
/// than 204), else <see cref="Results.Empty"/>: a redirect, a 304 and a 204 have no body. Any other return value passes
/// through unchanged. Added by <c>WithXResultSupport()</c>.</remarks>
```

Line 82 `if (!result.IsSuccess)` → `if (result.IsFailure)`; line 111 `return result.GetObjectValue() ?? Results.Empty;` →

```csharp
		return ResultHeaderWriter.CarriesBody(result) && result.GetObjectValue() is { } value ? value : Results.Empty;
```

`AspNetCore.Net/Behaviors/DataUnitOfWorkBehavior.cs:60` `if (response is System.Results.Result { IsSuccess: false })` → `if (response is System.Results.Result { IsFailure: true })`.

Tests whose 200 carried a `Location` (no longer written):

```bash
perl -pi -e 's/Result\.Success\(\)\.WithLocation\(/Result.Created().WithLocation(/g' AspNetCore.Net.Tests/ResultHeaderWriterTests.cs
perl -pi -e 's/Result\.Success\(42\)\.WithHeader\("X-Id", "7"\)/Result.Created(42).WithHeader("X-Id", "7")/' AspNetCore.Net.Tests/ResultFilterPassTests.cs
```

- [ ] **Step 4: Run to green**

`LIBS="System.Net/System.Net.csproj AspNetCore.Net/AspNetCore.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj System.Handlers.Tests/System.Handlers.Tests.csproj System.Rests.Tests/System.Rests.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings.

- [ ] **Step 5: Docs**

- `System.Net/README.md:200`: "`IsSuccess` is true for 2xx, `IsInformational` for 1xx, and `IsFailure` for everything else." → "`IsSuccess` is true for 2xx, `IsInformational` for 1xx, `IsFailure` for 4xx and 5xx; a redirect (3xx) is neither a success nor a failure."
- `System.Net/README.md:589` `// true  (not 2xx, not 1xx)` → `// true  (4xx or 5xx)`; `:595` `// InvalidOperationException for a success or informational code` → `// InvalidOperationException unless 4xx or 5xx`.
- `RESULT_PATTERN.md:34` `// neither 1xx nor 2xx (3xx included)` → `// 4xx and 5xx (a 3xx is not a failure)`; `:267` `// any code outside 100-299, redirects (3xx) included` → `// 400-599`.
- `AspNetCore.Net/README.md:177-178` becomes "- a `Result` that is not a failure is written with its status, `Location` (a 201 or a 3xx) and headers, then its value when its status carries a body (a 2xx other than 204); a redirect, a 304, a 204 and a result without a value are answered with their status and no body;"; `:201-202` becomes "- for a 201 or a redirect (3xx), the `Location`: escaped, non-ASCII characters percent-encoded as UTF-8, an absolute URI's host in IDN form; no other status carries one;".

- [ ] **Step 6: Commit**

```bash
git add System.Net System.Net.Tests AspNetCore.Net AspNetCore.Net.Tests RESULT_PATTERN.md
git commit -m "System.Net, AspNetCore.Net: a failure is 4xx or 5xx; a redirect is written with its Location and no body; a 204 or 304 never carries a body; the unit of work commits a redirect"
```

---

### Task B.4: The exception map, and the application's mapper first (B4)

**Files:**
- Create: `System.Net/IExceptionStatusMapper.cs`
- Modify: `System.Net/ExceptionExtensions.cs:17-23` (usings), `:137-174` (`GetHttpStatusCode`)
- Modify: `System.Net/HttpStatusCodeExtensions.cs:17-18` (usings), `:399-430` (`GetException`)
- Modify: `AspNetCore.Net/Http/HttpResultContext.cs:17-23` (usings), `:46-79`
- Modify: `AspNetCore.Net/Http/ResultFailureWriter.cs:53-56` (no problem body for a non-failure)
- Modify: `System.Rests/RestClient.cs:291-305` (a client-side `TimeoutException` stays 408)
- Modify tests: `System.Net.Tests/ExceptionExtensionsTests.cs:1-5` (usings), `:164-201` (theory data), `System.Net.Tests/HttpStatusCodeExtensionsTests.cs:311-350`, `AspNetCore.Net.Tests/AspNetCoreCorrectnessTests.cs` (lines 236, 307, 347, 370, 383), `AspNetCore.Net.Tests/ResultProblemDetailsServiceTests.cs` (lines 207, 216, 226, 235), `System.Handlers.Tests/ExceptionRecoveryTests.cs:51`, `System.Rests.Tests/RestClientCorrectnessTests.cs` (new test), `AspNetCore.Net.Tests/ResultHardeningTests.cs` (new tests)
- Modify docs: `System.Net/README.md:599,611,622-643`, `AspNetCore.Net/README.md:123-145`

**Interfaces:**
- Produces: `public interface IExceptionStatusMapper { bool TryGetStatusCode(Exception exception, out HttpStatusCode statusCode); }` (namespace `System`).
- Produces: `GetHttpStatusCode(this Exception)` — `ResultException` → its result's status; `ValidationException` → 400; `AuthenticationException` → 401; `UnauthorizedAccessException`, `SecurityException` → 403; `DBConcurrencyException` → 409; `TimeoutException` → 504; `HttpRequestException` → 504 when its inner exception is a `TimeoutException` or it carries 408/504, else 502; `OperationCanceledException` → 504 when caused by a `TimeoutException`, else 499; anything else → 500.
- Produces: `GetException(this HttpStatusCode, string, Exception?)` — 401 `AuthenticationException`, 403 `UnauthorizedAccessException`, 500 `InvalidOperationException`, 504 `TimeoutException`, any other 4xx/5xx a `ResultException` carrying the code, any other code an `HttpRequestException` carrying it; `code.GetException(m).GetHttpStatusCode() == code` for every 4xx and 5xx.
- Produces: `internal const HttpStatusCode HttpResultContext.ClientClosedRequest = (HttpStatusCode)499;` (used by B.5, B.10).
- Produces: `HttpResultContext.ToResult(Exception, HttpContext)` — the registered `IExceptionStatusMapper` first, for every exception; then `BadHttpRequestException`, `ResultException`; then `EventStreamConcurrencyException` → 409; then `GetHttpStatusCode`, whose 499 becomes 500 unless `RequestAborted` is signalled.

- [ ] **Step 1: Write the failing tests**

`System.Net.Tests/ExceptionExtensionsTests.cs`: add `using System.Results;` to the usings (after `using System.Net;`), and replace the theory data and the nested exception (lines 164-201) with:

```csharp
	public static TheoryData<Exception, HttpStatusCode> ExceptionToStatusCode => new()
	{
		{ new ResultException(Result.Failure(HttpStatusCode.Conflict)), HttpStatusCode.Conflict },
		{ new ValidationException("invalid"), HttpStatusCode.BadRequest },
		{ new MultipleValidationException([new ValidationResult("invalid")]), HttpStatusCode.BadRequest },
		{ new AuthenticationException(), HttpStatusCode.Unauthorized },
		{ new UnauthorizedAccessException(), HttpStatusCode.Forbidden },
		{ new SecurityException(), HttpStatusCode.Forbidden },
		{ new System.Data.DBConcurrencyException(), HttpStatusCode.Conflict },
		{ new TimeoutException(), HttpStatusCode.GatewayTimeout },
		{ new HttpRequestException("m"), HttpStatusCode.BadGateway },
		{ new HttpRequestException("m", null, HttpStatusCode.NotFound), HttpStatusCode.BadGateway },
		{ new HttpRequestException("m", null, HttpStatusCode.Conflict), HttpStatusCode.BadGateway },
		{ new HttpRequestException("m", null, HttpStatusCode.RequestTimeout), HttpStatusCode.GatewayTimeout },
		{ new HttpRequestException("m", null, HttpStatusCode.GatewayTimeout), HttpStatusCode.GatewayTimeout },
		{ new HttpRequestException("m", new TimeoutException()), HttpStatusCode.GatewayTimeout },
		{ new OperationCanceledException("m", new TimeoutException()), HttpStatusCode.GatewayTimeout },
		{ new TaskCanceledException("m", new TimeoutException()), HttpStatusCode.GatewayTimeout },
		{ new OperationCanceledException(), (HttpStatusCode)499 },
		{ new TaskCanceledException(), (HttpStatusCode)499 },
		// defect: these answered 400, 404, 405, 422 or 501: a bug of the server reported as the client's fault
		{ new ArgumentException("bad arg"), HttpStatusCode.InternalServerError },
		{ new ArgumentNullException("param"), HttpStatusCode.InternalServerError },
		{ new ArgumentOutOfRangeException("param"), HttpStatusCode.InternalServerError },
		{ new FormatException(), HttpStatusCode.InternalServerError },
		{ new KeyNotFoundException(), HttpStatusCode.InternalServerError },
		{ new FileNotFoundException("file missing"), HttpStatusCode.InternalServerError },
		{ new DirectoryNotFoundException(), HttpStatusCode.InternalServerError },
		{ new NotSupportedException(), HttpStatusCode.InternalServerError },
		{ new InvalidDataException(), HttpStatusCode.InternalServerError },
		{ new NotImplementedException(), HttpStatusCode.InternalServerError },
		{ new InvalidOperationException(), HttpStatusCode.InternalServerError },
		{ new IOException(), HttpStatusCode.InternalServerError },
		{ new SynchronizationLockException(), HttpStatusCode.InternalServerError },
		{ new InvalidProgramException(), HttpStatusCode.InternalServerError },
		{ new System.Net.WebException(), HttpStatusCode.InternalServerError },
		{ new System.Data.DuplicateNameException(), HttpStatusCode.InternalServerError },
		{ new Exception(), HttpStatusCode.InternalServerError },
		{ new OrderNotFoundException(), HttpStatusCode.InternalServerError },
	};

	private sealed class OrderNotFoundException : KeyNotFoundException;
```

`System.Net.Tests/HttpStatusCodeExtensionsTests.cs`: add `using System.Results;` after `using System.Net;`; replace lines 311-350 (the two theories `GetException_MappedStatus_ReturnsSpecificException` and `GetException_OtherStatus_ReturnsHttpRequestExceptionCarryingTheCode`) with:

```csharp
	[Theory]
	[InlineData(HttpStatusCode.Unauthorized, typeof(AuthenticationException))]
	[InlineData(HttpStatusCode.Forbidden, typeof(UnauthorizedAccessException))]
	[InlineData(HttpStatusCode.InternalServerError, typeof(InvalidOperationException))]
	[InlineData(HttpStatusCode.GatewayTimeout, typeof(TimeoutException))]
	public void GetException_MappedStatus_ReturnsSpecificException(HttpStatusCode code, Type expectedType)
	{
		Exception ex = code.GetException("message");

		Assert.IsType(expectedType, ex);
		Assert.Equal("message", ex.Message);
	}

	[Theory] // B4: no BCL exception means these codes any more, a ResultException carries them
	[InlineData(HttpStatusCode.BadRequest)]
	[InlineData(HttpStatusCode.NotFound)]
	[InlineData(HttpStatusCode.MethodNotAllowed)]
	[InlineData(HttpStatusCode.RequestTimeout)]
	[InlineData(HttpStatusCode.Conflict)]
	[InlineData(HttpStatusCode.UnprocessableContent)]
	[InlineData(HttpStatusCode.TooManyRequests)]
	[InlineData(HttpStatusCode.NotImplemented)]
	[InlineData(HttpStatusCode.BadGateway)]
	[InlineData(HttpStatusCode.ServiceUnavailable)]
	public void GetException_OtherFailureStatus_ReturnsAResultExceptionCarryingTheCode(HttpStatusCode code)
	{
		var inner = new InvalidOperationException("inner");

		Exception ex = code.GetException("message", inner);

		ResultException resultException = Assert.IsType<ResultException>(ex);
		Assert.Equal(code, resultException.Result.StatusCode);
		Assert.Equal("message", resultException.Message);
		Assert.Same(inner, resultException.InnerException);
	}

	[Theory]
	[InlineData(HttpStatusCode.OK)]
	[InlineData(HttpStatusCode.Found)]
	public void GetException_NonFailureStatus_ReturnsHttpRequestExceptionCarryingTheCode(HttpStatusCode code)
	{
		Exception ex = code.GetException("message");

		HttpRequestException httpException = Assert.IsType<HttpRequestException>(ex);
		Assert.Equal(code, httpException.StatusCode);
	}
```

(`GetException_ThenGetHttpStatusCode_ReturnsTheSameCode`, lines 352-374, stays as it is: it holds again.)

Append to `ResultHardeningTests` (add `using System.Events.DomainEvents;` to its usings):

```csharp
	[Fact] // B4: the application's mapping comes first
	public async Task Middleware_MappedException_AnswersTheMappedStatus()
	{
		DefaultHttpContext context = Context(services => services.AddSingleton<IExceptionStatusMapper>(new StatusMapper()));

		await MiddlewareAsync(context, _ => throw new OrderMissingException());

		Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
		Assert.Contains("\"status\":404", await BodyAsync(context), StringComparison.Ordinal);
	}

	[Fact] // defect: an ArgumentException deep in the server answered 400 with its message
	public async Task Middleware_UnmappedArgumentException_IsA500WithoutItsMessage()
	{
		DefaultHttpContext context = Context();

		await MiddlewareAsync(context, _ => throw new ArgumentException("column Secret is null"));

		Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
		Assert.DoesNotContain("Secret", await BodyAsync(context), StringComparison.Ordinal);
	}

	[Fact] // B4: a lost append race is a conflict the client can retry
	public async Task Middleware_EventStreamConcurrency_IsAConflict()
	{
		DefaultHttpContext context = Context();

		await MiddlewareAsync(context, _ => throw new EventStreamConcurrencyException(Guid.NewGuid(), 3, 4));

		Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
	}

	[Fact] // B3: an exception the application answers with a redirect is written without problem details
	public async Task Middleware_ExceptionMappedToARedirect_IsAnEmptyBody()
	{
		DefaultHttpContext context = Context(services => services.AddSingleton<IExceptionStatusMapper>(new StatusMapper()));

		await MiddlewareAsync(context, _ => throw new OrderMovedException());

		Assert.Equal(StatusCodes.Status303SeeOther, context.Response.StatusCode);
		Assert.Equal(string.Empty, await BodyAsync(context));
	}

	private sealed class OrderMissingException : Exception;

	private sealed class OrderMovedException : Exception;

	private sealed class StatusMapper : IExceptionStatusMapper
	{
		public bool TryGetStatusCode(Exception exception, out HttpStatusCode statusCode)
		{
			statusCode = exception switch
			{
				OrderMissingException => HttpStatusCode.NotFound,
				OrderMovedException => HttpStatusCode.SeeOther,
				_ => default,
			};
			return statusCode != default;
		}
	}
```

Append to `System.Rests.Tests/RestClientCorrectnessTests.cs`, as the last member of `RestClientCorrectnessTests`:

```csharp
	[Fact] // B4: a timeout raised on the client stays a 408; System.Net's 504 is the server side of an upstream timeout
	public async Task ClientSideTimeoutException_IsA408()
	{
		TimeoutException failure = new("the handler timed out");
		await using ServiceProvider provider = BuildProvider(new RestClientBehaviourTests.StubHandler((Func<CancellationToken, HttpResponseMessage>)(_ => throw failure)));

		using RestResponse response = await SendAsync(provider, new PingRequest());

		Assert.Equal(HttpStatusCode.RequestTimeout, response.Result.StatusCode);
		Assert.Same(failure, response.Result.Exception);
	}
```

- [ ] **Step 2: Run, expect failure**

`LIBS="System.Net/System.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~ExceptionExtensionsTests|FullyQualifiedName~HttpStatusCodeExtensionsTests"` → FAIL (`GetHttpStatusCode_MapsExceptionToStatusCode` rows for `ResultException`, `DBConcurrencyException`, `TimeoutException`, every `HttpRequestException`, `ArgumentException`…; `GetException_OtherFailureStatus_…`). `AspNetCore.Net.Tests` does not compile yet (`IExceptionStatusMapper` missing): expected.

- [ ] **Step 3: Implement**

`System.Net/IExceptionStatusMapper.cs` (license header, then):

```csharp
using System.Net;

namespace System;

/// <summary>
/// Maps an exception to the HTTP status code it answers with, before the built-in mapping of
/// <see cref="ExceptionExtensions.GetHttpStatusCode(Exception)"/>.
/// </summary>
/// <remarks>Register one implementation (<c>services.AddSingleton&lt;IExceptionStatusMapper, MyMapper&gt;()</c>):
/// Xpandables.AspNetCore.Net's result middleware and problem details service consult it first, for every exception they
/// answer. An exception the application does not map returns <see langword="false"/>, and the built-in mapping
/// applies.</remarks>
public interface IExceptionStatusMapper
{
	/// <summary>Gets the status code <paramref name="exception"/> answers with.</summary>
	/// <param name="exception">The exception to map.</param>
	/// <param name="statusCode">The status code, when the exception is mapped.</param>
	/// <returns><see langword="true"/> when the exception is mapped; otherwise <see langword="false"/>.</returns>
	bool TryGetStatusCode(Exception exception, out HttpStatusCode statusCode);
}
```

`System.Net/ExceptionExtensions.cs`: add `using System.Data;` after `using System.ComponentModel.DataAnnotations;` (line 18); replace lines 137-174 with:

```csharp
	// Non-standard "client closed request" (nginx). HttpStatusCode has no member for it.
	private const HttpStatusCode ClientClosedRequest = (HttpStatusCode)499;

	/// <summary>
	/// Maps the provided exception to the HTTP status code a server answers it with.
	/// </summary>
	/// <remarks>The first matching rule wins: a <see cref="ResultException"/> returns its result's status;
	/// <see cref="ValidationException"/> returns 400; <see cref="AuthenticationException"/> returns 401;
	/// <see cref="UnauthorizedAccessException"/> and <see cref="SecurityException"/> return 403;
	/// <see cref="DBConcurrencyException"/> returns 409; <see cref="TimeoutException"/> returns 504; an
	/// <see cref="HttpRequestException"/> (a call to an upstream service failed) returns 504 when its inner exception is a
	/// <see cref="TimeoutException"/> or it carries 408 or 504, else 502; an <see cref="OperationCanceledException"/>
	/// caused by a <see cref="TimeoutException"/> returns 504, any other the non-standard 499 (client closed request),
	/// which a host answers as 500 when the request was not aborted; anything else, an <see cref="ArgumentException"/>,
	/// a <see cref="KeyNotFoundException"/> or a <see cref="NotSupportedException"/> included, is a failure of the server
	/// and returns 500. An application maps its own exceptions with <see cref="IExceptionStatusMapper"/>.</remarks>
	/// <param name="exception">The exception to map to an HTTP status code.</param>
	/// <returns>The corresponding HTTP status code.</returns>
	public static HttpStatusCode GetHttpStatusCode(this Exception exception)
	{
		ArgumentNullException.ThrowIfNull(exception);

		return exception switch
		{
			ResultException { Result.StatusCode: var resultStatus } => resultStatus,
			ValidationException => HttpStatusCode.BadRequest,
			AuthenticationException => HttpStatusCode.Unauthorized,
			UnauthorizedAccessException or SecurityException => HttpStatusCode.Forbidden,
			DBConcurrencyException => HttpStatusCode.Conflict,
			TimeoutException => HttpStatusCode.GatewayTimeout,
			HttpRequestException { InnerException: TimeoutException } => HttpStatusCode.GatewayTimeout,
			HttpRequestException { StatusCode: HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout } => HttpStatusCode.GatewayTimeout,
			HttpRequestException => HttpStatusCode.BadGateway,
			OperationCanceledException { InnerException: TimeoutException } => HttpStatusCode.GatewayTimeout,
			OperationCanceledException => ClientClosedRequest,
			_ => HttpStatusCode.InternalServerError
		};
	}
```

`System.Net/HttpStatusCodeExtensions.cs`: add `using System.Results;` after `using System.Net;` (line 17); replace lines 399-430 (`GetException` and its docs) with:

```csharp
		/// <summary>
		/// Maps the current HTTP status code to an exception with the specified message, which
		/// <see cref="ExceptionExtensions.GetHttpStatusCode(Exception)"/> maps back to the same code.
		/// </summary>
		/// <remarks>A BCL exception is returned where it has that meaning: 401 <see cref="AuthenticationException"/>, 403
		/// <see cref="UnauthorizedAccessException"/>, 500 <see cref="InvalidOperationException"/> and 504
		/// <see cref="TimeoutException"/>. Every other 4xx and 5xx code returns a <see cref="ResultException"/> whose result
		/// carries the code, so that <c>code.GetException(message).GetHttpStatusCode()</c> returns <c>code</c> for every 4xx
		/// and 5xx code. Any other code returns an <see cref="HttpRequestException"/> whose
		/// <see cref="HttpRequestException.StatusCode"/> carries it.</remarks>
		/// <param name="message">The message to include in the created exception. Cannot be null.</param>
		/// <param name="innerException">An optional inner exception to include as the cause of the returned exception.</param>
		/// <returns>An exception instance corresponding to the current HTTP status code, initialized with the specified message.</returns>
		public Exception GetException(string message, Exception? innerException = null)
		{
			ArgumentNullException.ThrowIfNull(message);

			return statusCode switch
			{
				HttpStatusCode.Unauthorized => new AuthenticationException(message, innerException),
				HttpStatusCode.Forbidden => new UnauthorizedAccessException(message, innerException),
				HttpStatusCode.InternalServerError => new InvalidOperationException(message, innerException),
				HttpStatusCode.GatewayTimeout => new TimeoutException(message, innerException),
				_ when statusCode.IsFailure => innerException is null
					? new ResultException(message, Result.Failure(statusCode))
					: new ResultException(message, Result.Failure(statusCode), innerException),
				_ => new HttpRequestException(message, innerException, statusCode)
			};
		}
```

`AspNetCore.Net/Http/HttpResultContext.cs`: add `using System.Events.DomainEvents;` after `using System.Net;` (line 17); replace lines 46-79 (from the `/// <summary>The failure <paramref name="exception"/> becomes` comment to the end of `FromException`) with:

```csharp
	/// <summary>The non-standard 499 (client closed request) <see cref="ExceptionExtensions.GetHttpStatusCode"/> gives a
	/// cancellation.</summary>
	internal const HttpStatusCode ClientClosedRequest = (HttpStatusCode)499;

	/// <summary>The failure <paramref name="exception"/> becomes, with the registered status texts; its message (as
	/// title) only in development.</summary>
	/// <remarks>The registered <see cref="IExceptionStatusMapper"/> is consulted first, for every exception.</remarks>
	internal static Result ToResult(Exception exception, HttpContext context)
	{
		if (exception is TargetInvocationException { InnerException: { } inner })
		{
			exception = inner;
		}

		if (context.RequestServices.GetService<IExceptionStatusMapper>() is { } mapper
			&& mapper.TryGetStatusCode(exception, out HttpStatusCode mapped))
		{
			return FromException(exception, mapped, context);
		}

		return exception switch
		{
			BadHttpRequestException badHttpRequest => badHttpRequest.ToResult(context),
			ResultException resultException => resultException.Result,
			_ => FromException(exception, StatusCodeOf(exception, context), context)
		};
	}

	/// <summary>The status of an exception the application does not map: 409 for a lost append race
	/// (<see cref="EventStreamConcurrencyException"/>), else <see cref="ExceptionExtensions.GetHttpStatusCode"/>, whose
	/// 499 is a server failure (500) unless the request was aborted: an application token cancelled the work.</summary>
	private static HttpStatusCode StatusCodeOf(Exception exception, HttpContext context)
	{
		HttpStatusCode statusCode = exception is EventStreamConcurrencyException
			? HttpStatusCode.Conflict
			: exception.GetHttpStatusCode();

		return statusCode == ClientClosedRequest && !context.RequestAborted.IsCancellationRequested
			? HttpStatusCode.InternalServerError
			: statusCode;
	}

	private static Result FromException(Exception exception, HttpStatusCode statusCode, HttpContext context)
	{
		IHttpStatusCodeExtension statusTexts = StatusCodeExtension(context);
		return exception
			.ToResult(statusCode, IsDevelopment(context) ? exception.Message : statusTexts.GetTitle(statusCode))
			.WithDetail(statusTexts.GetDetail(statusCode));
	}
```

`AspNetCore.Net/Http/ResultFailureWriter.cs`, replace lines 53-56:

```csharp
		// Started, nothing more can be written; a status that is not a failure (an application mapping can answer an
		// exception with a redirect) has no problem details.
		if (context.Response.HasStarted || !result.IsFailure)
		{
			return;
		}
```

`System.Rests/RestClient.cs`: in the `<remarks>` of `GetFailureStatusCode` (lines 285-292) append before `</remarks>`: "A `TimeoutException` raised on the client → `408`: the `504` of System.Net is the server side of an upstream timeout."; insert before line 304 (`_ => exception.GetHttpStatusCode()`):

```csharp
		TimeoutException => HttpStatusCode.RequestTimeout,
```

Callers whose exception no longer maps to 404 (tests of the mapping use a `ResultException` now):

```bash
perl -pi -e 's/throw new KeyNotFoundException\("(no order 42|missing)"\)/throw new ResultException(Result.Failure(HttpStatusCode.NotFound))/g' AspNetCore.Net.Tests/AspNetCoreCorrectnessTests.cs
perl -pi -e 's/new KeyNotFoundException\("no order 42"\)/new ResultException(Result.Failure(HttpStatusCode.NotFound))/g' AspNetCore.Net.Tests/ResultProblemDetailsServiceTests.cs
```

`System.Handlers.Tests/ExceptionRecoveryTests.cs:51` `Assert.Equal(HttpStatusCode.NotFound, exception.GetHttpStatusCode());` → `Assert.Equal("translated", exception.Message);` (the test checks that the translator's exception propagates).

- [ ] **Step 4: Run to green**

`LIBS="System.Net/System.Net.csproj System.Rests/System.Rests.csproj AspNetCore.Net/AspNetCore.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj System.Rests.Tests/System.Rests.Tests.csproj System.Handlers.Tests/System.Handlers.Tests.csproj AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings.

- [ ] **Step 5: Docs**

- `System.Net/README.md:599` `Exception ex = code.GetException("User not found"); // KeyNotFoundException` → `Exception ex = code.GetException("User not found"); // ResultException carrying 404`; `:611` `HttpStatusCode code = new ArgumentNullException("id").GetHttpStatusCode();   // 400` → `HttpStatusCode code = new ValidationException("Name is required.").GetHttpStatusCode();   // 400`.
- `System.Net/README.md:622-643` (the table "Status code ⇄ exception mapping" and the paragraph after it) becomes:

```markdown
| Exception (first match wins) | Status |
|------------------------------|--------|
| `ResultException` | its result's status |
| `ValidationException` (and `MultipleValidationException`) | 400 |
| `AuthenticationException` | 401 |
| `UnauthorizedAccessException`, `SecurityException` | 403 |
| `DBConcurrencyException` | 409 |
| `TimeoutException` | 504 |
| `HttpRequestException` whose inner exception is a `TimeoutException`, or carrying 408 or 504 | 504 |
| any other `HttpRequestException` (an upstream call failed) | 502 |
| `OperationCanceledException` caused by a `TimeoutException` | 504 |
| any other `OperationCanceledException` | 499 (client closed request); a host answers 500 when the request was not aborted |
| anything else (`ArgumentException`, `FormatException`, `KeyNotFoundException`, `FileNotFoundException`, `NotSupportedException`, `InvalidDataException`, `NotImplementedException`…) | 500 |

An exception of the application maps through an `IExceptionStatusMapper` registered in the container
(`services.AddSingleton<IExceptionStatusMapper, MyMapper>()`): Xpandables.AspNetCore.Net consults it first.

`HttpStatusCode.GetException(message)` is the inverse: 401 `AuthenticationException`, 403 `UnauthorizedAccessException`,
500 `InvalidOperationException`, 504 `TimeoutException`, a `ResultException` carrying the code for every other 4xx and
5xx code, so `code.GetException(m).GetHttpStatusCode() == code` for every 4xx and 5xx code, and an
`HttpRequestException` carrying the code for any other code.
```

- `AspNetCore.Net/README.md:123-145` (the "### Exceptions" text and table): the sentence after the heading ends "…The exception is logged first. The registered `IExceptionStatusMapper` (System.Net) is consulted first, for every exception." and the table rows from `| ValidationException / MultipleValidationException | 400 …` to the last row become:

```markdown
| `ValidationException` / `MultipleValidationException` | 400 with the member errors |
| `AuthenticationException` | 401 |
| `UnauthorizedAccessException`, `SecurityException` | 403 |
| `DBConcurrencyException`, `EventStreamConcurrencyException` (a lost append race) | 409 |
| `TimeoutException` | 504 |
| `HttpRequestException` (an upstream call failed) | 502; 504 when it carries 408/504 or wraps a `TimeoutException` |
| `OperationCanceledException` wrapping a `TimeoutException` | 504 |
| any other `OperationCanceledException` (an application token) | 500 |
| anything else (`ArgumentException`, `KeyNotFoundException`, `NotSupportedException`…) | 500, without the exception's message outside development |
```

- [ ] **Step 6: Commit**

```bash
git add System.Net System.Net.Tests System.Rests System.Rests.Tests AspNetCore.Net AspNetCore.Net.Tests System.Handlers.Tests
git commit -m "System.Net: the exception map answers a server bug with 500, an upstream failure with 502/504, a lost race with 409; IExceptionStatusMapper comes first in AspNetCore.Net"
```

---

### Task B.5: 499 only for an aborted request, in the endpoint filter too (B5)

**Files:**
- Modify: `AspNetCore.Net/Http/HttpResultContext.cs` (new member after `ClientClosedRequest`)
- Modify: `AspNetCore.Net/Http/ResultEndpointFilter.cs:75-80` (`WriteAsync`)
- Modify tests: `AspNetCore.Net.Tests/ResultHardeningTests.cs` (new tests)

**Interfaces:**
- Consumes: `HttpResultContext.ClientClosedRequest` (B.4).
- Produces: `internal static Result HttpResultContext.AsServerFailure(Result result, HttpContext context)` — a 500 with the registered 500 texts, the result's errors, headers, extensions and exception (used by B.10).

- [ ] **Step 1: Write the failing tests** — append to `ResultHardeningTests`:

```csharp
	[Fact] // defect: the filter wrote 499 to a client that was still there
	public async Task Filter_ClientClosedRequestOnALiveRequest_IsA500()
	{
		DefaultHttpContext context = Context();

		_ = await FilterAsync(context, _ => new OperationCanceledException().ToResult());

		Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
		Assert.Contains($"\"title\":\"{HttpStatusCode.InternalServerError.Title}\"", await BodyAsync(context), StringComparison.Ordinal);
	}

	[Fact]
	public async Task Filter_ClientClosedRequestOnAnAbortedRequest_StaysA499()
	{
		DefaultHttpContext context = Context();
		context.RequestAborted = new CancellationToken(canceled: true);

		_ = await FilterAsync(context, _ => new OperationCanceledException().ToResult());

		Assert.Equal(499, context.Response.StatusCode);
	}
```

- [ ] **Step 2: Run, expect failure**

`LIBS="AspNetCore.Net/AspNetCore.Net.csproj" TESTS="AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~ResultHardeningTests"` → FAIL: `Filter_ClientClosedRequestOnALiveRequest_IsA500` (expected 500, actual 499).

- [ ] **Step 3: Implement**

`AspNetCore.Net/Http/HttpResultContext.cs`, after the `ClientClosedRequest` constant:

```csharp

	/// <summary>A 499 the request did not cause, as the server failure (500) it is: the registered 500 texts, and the
	/// result's errors, headers, extensions and exception.</summary>
	/// <remarks>Shared with the MVC result filter (Xpandables.AspNetCore.Mvc).</remarks>
	internal static Result AsServerFailure(Result result, HttpContext context)
	{
		IHttpStatusCodeExtension statusTexts = StatusCodeExtension(context);
		Result failure = Result.Failure(HttpStatusCode.InternalServerError)
			.WithTitle(statusTexts.GetTitle(HttpStatusCode.InternalServerError))
			.WithDetail(statusTexts.GetDetail(HttpStatusCode.InternalServerError));

		// Read through the flags: a collection the source does not hold is created on neither result.
		if (result.HasErrors)
		{
			failure = failure.WithErrors(result.Errors);
		}

		if (result.HasHeaders)
		{
			failure = failure.WithHeaders(result.Headers);
		}

		if (result.HasExtensions)
		{
			failure = failure.WithExtensions(result.Extensions);
		}

		return result.Exception is { } exception ? failure.WithException(exception) : failure;
	}
```

`AspNetCore.Net/Http/ResultEndpointFilter.cs`, in `WriteAsync` insert after the `if (objectResult is not Result result) { … }` block (after line 80):

```csharp

		// A 499 the request did not cause (an application token cancelled the work) is a server failure, as the result
		// middleware answers it; to an aborted request it is kept, though no one reads it.
		if (result.StatusCode == HttpResultContext.ClientClosedRequest && !httpContext.RequestAborted.IsCancellationRequested)
		{
			result = HttpResultContext.AsServerFailure(result, httpContext);
		}
```

and in the remarks of the class (as set by B.3) append: "A 499 result on a request that was not aborted is written as 500."

- [ ] **Step 4: Run to green** — `LIBS="AspNetCore.Net/AspNetCore.Net.csproj" TESTS="AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS (the allocation pins of `ResultFilterPassTests` included).

- [ ] **Step 5: Docs** — `AspNetCore.Net/README.md`, in the "### Result Endpoint Filter" list (after the failure bullet, line 179) add: "- a 499 (client closed request) on a request that was not aborted is written as a 500, as the middleware answers it;".

- [ ] **Step 6: Commit**

```bash
git add AspNetCore.Net AspNetCore.Net.Tests
git commit -m "AspNetCore.Net: the endpoint filter writes a 499 on a live request as 500, as the middleware does"
```

---

### Task B.6: The response is cleared before an error is written (B8)

**Files:**
- Modify: `AspNetCore.Net/Http/ResultFailureWriter.cs:26-34` (remarks), `:45-51`
- Modify tests: `AspNetCore.Net.Tests/ResultHardeningTests.cs` (new tests)

**Interfaces:**
- Produces: `ResultFailureWriter.WriteAsync(HttpContext, Result, Exception?, IProblemDetailsService?)` — calls `HttpResponse.Clear()` (headers removed, status 200, buffered body emptied) when the response has not started, then writes headers and problem details.

- [ ] **Step 1: Write the failing tests** — append to `ResultHardeningTests`:

```csharp
	[Fact] // defect: what the endpoint set before failing went out with the failure
	public async Task Filter_Failure_DropsWhatTheEndpointSetBefore()
	{
		DefaultHttpContext context = Context();

		_ = await FilterAsync(context, http =>
		{
			http.Response.Headers["X-Partial"] = "1";
			http.Response.StatusCode = StatusCodes.Status201Created;
			return Result.Failure(HttpStatusCode.Conflict);
		});

		Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
		Assert.False(context.Response.Headers.ContainsKey("X-Partial"));
	}

	[Fact]
	public async Task Middleware_Exception_DropsWhatTheEndpointSetBefore()
	{
		DefaultHttpContext context = Context();

		await MiddlewareAsync(context, async http =>
		{
			http.Response.Headers["X-Partial"] = "1";
			http.Response.ContentType = "text/csv";
			await http.Response.Body.WriteAsync("partial,"u8.ToArray());
			throw new InvalidOperationException("boom");
		});

		Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
		Assert.False(context.Response.Headers.ContainsKey("X-Partial"));
		Assert.StartsWith("application/problem+json", context.Response.ContentType, StringComparison.Ordinal);
		Assert.StartsWith("{", await BodyAsync(context), StringComparison.Ordinal);
	}
```

- [ ] **Step 2: Run, expect failure** — `LIBS="AspNetCore.Net/AspNetCore.Net.csproj" TESTS="AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~ResultHardeningTests"` → FAIL: `X-Partial` still present; the middleware body starts with `partial,` and the content type is `text/csv`.

- [ ] **Step 3: Implement** — `AspNetCore.Net/Http/ResultFailureWriter.cs`. In the class remarks (lines 26-34) add a first paragraph: `/// <para>Before writing, the response is cleared (<see cref="HttpResponse.Clear"/>) when it has not started: the headers the endpoint set, its status and its buffered body do not go out with the failure. Headers set again when the response starts (<see cref="HttpResponse.OnStarting(Func{Task})"/>, as the correlation header is) are kept.</para>`. Replace line 51 (`await HeaderWriter(context).WriteAsync(context, result).ConfigureAwait(false);`) with:

```csharp
		// Nothing the endpoint set before failing goes out with the failure: its headers, its status, its buffered body.
		if (!context.Response.HasStarted)
		{
			context.Response.Clear();
		}

		await HeaderWriter(context).WriteAsync(context, result).ConfigureAwait(false);
```

- [ ] **Step 4: Run to green** — `LIBS="AspNetCore.Net/AspNetCore.Net.csproj" TESTS="AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS (`EventContextMiddlewareTests.CorrelationHeader_SurvivesAResponseClearedBeforeItStarts` included).

- [ ] **Step 5: Docs** — `AspNetCore.Net/README.md`, at the end of the paragraph under "### Exceptions" (line 125) and of the failure bullet of "### Result Endpoint Filter" (line 179) add: "Before an error is written, the response is cleared when it has not started: headers the endpoint set, its status and its buffered body are dropped."

- [ ] **Step 6: Commit**

```bash
git add AspNetCore.Net AspNetCore.Net.Tests
git commit -m "AspNetCore.Net: the response is cleared before a failure is written"
```

---

### Task B.7: A client failure is information, a server failure an error (B9)

**Files:**
- Modify: `AspNetCore.Net/Http/ResultLog.cs:27-68`
- Modify: `AspNetCore.Net/Http/ResultEndpointFilter.cs:84`
- Modify: `AspNetCore.Net/Http/ResultMiddleware.cs:64-76`
- Modify: `AspNetCore.Mvc/Filters/ControllerResultFilter.cs:61`
- Modify tests: `AspNetCore.Net.Tests/ResultLogTests.cs` (replaced), `AspNetCore.Mvc.Tests/ControllerResultTests.cs:46-62` (`ControllerResultFilter_Failure_IsLoggedAsOnTheMinimalApiPath`)
- Modify docs: `AspNetCore.Net/README.md:225-233`, `AspNetCore.Mvc/README.md:79-80`

**Interfaces:**
- Produces: `internal static void ResultLog.Failure(ILogger logger, HttpContext context, Result result, Exception? exception)` — a 4xx at Information (event 1: method, path, status, error keys, never their values), a 5xx at Error (event 2: method, path, status, with `exception`); any other status is not logged here. `LogResultFailure` and `LogUnhandledException` are removed; `LogResultCompleted` (event 3, Debug) stays.

- [ ] **Step 1: Write the failing tests** — replace `AspNetCore.Net.Tests/ResultLogTests.cs` entirely (license header, then):

```csharp
namespace AspNetCore.Net.Tests;

using System.Net;
using System.Results;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>B9: a 4xx is the client's (Information, without the values it sent), a 5xx the server's (Error, with the exception).</summary>
public sealed class ResultLogTests
{
	[Fact] // defect: every failure was logged at Warning, with the values of its errors
	public async Task Filter_ClientFailure_IsInformation_WithTheKeysNotTheValues()
	{
		RecordingLoggerFactory loggers = new();
		DefaultHttpContext context = Context();

		_ = await new ResultEndpointFilter(loggers).InvokeAsync(
			new DefaultEndpointFilterInvocationContext(context),
			_ => ValueTask.FromResult<object?>(Result.Failure().WithError("email", "ada@example.org is taken")));

		LogEntry entry = Assert.Single(loggers.Entries);
		Assert.Equal("ResultMiddleware", entry.Category);
		Assert.Equal(LogLevel.Information, entry.Level);
		Assert.Equal(1, entry.EventId.Id);
		Assert.Contains("email", entry.Message, StringComparison.Ordinal);
		Assert.DoesNotContain("ada@example.org", entry.Message, StringComparison.Ordinal);
		Assert.Null(entry.Exception);
	}

	[Fact]
	public async Task Filter_ServerFailure_IsError_WithTheException()
	{
		RecordingLoggerFactory loggers = new();
		DefaultHttpContext context = Context();
		InvalidOperationException boom = new("boom");

		_ = await new ResultEndpointFilter(loggers).InvokeAsync(
			new DefaultEndpointFilterInvocationContext(context),
			_ => ValueTask.FromResult<object?>(Result.InternalServerError(boom)));

		LogEntry entry = Assert.Single(loggers.Entries);
		Assert.Equal(LogLevel.Error, entry.Level);
		Assert.Equal(2, entry.EventId.Id);
		Assert.Same(boom, entry.Exception);
	}

	[Fact]
	public async Task Middleware_UnhandledException_IsError_WithTheException()
	{
		RecordingLoggerFactory loggers = new();
		DefaultHttpContext context = Context();
		InvalidOperationException boom = new("boom");

		await new ResultMiddleware(loggers).InvokeAsync(context, _ => throw boom);

		LogEntry entry = Assert.Single(loggers.Entries);
		Assert.Equal(LogLevel.Error, entry.Level);
		Assert.Same(boom, entry.Exception);
	}

	[Fact] // a ResultException carrying a 404 is a client failure, whichever path answers it
	public async Task Middleware_ClientFailureException_IsInformation()
	{
		RecordingLoggerFactory loggers = new();
		DefaultHttpContext context = Context();

		await new ResultMiddleware(loggers).InvokeAsync(context, _ => throw new ResultException(Result.Failure(HttpStatusCode.NotFound)));

		LogEntry entry = Assert.Single(loggers.Entries);
		Assert.Equal(LogLevel.Information, entry.Level);
		Assert.Equal(1, entry.EventId.Id);
	}

	private static DefaultHttpContext Context()
	{
		DefaultHttpContext context = new()
		{
			RequestServices = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider()
		};
		context.Request.Method = "POST";
		context.Request.Path = "/orders";
		context.Response.Body = new MemoryStream();
		return context;
	}

	private sealed record LogEntry(string Category, LogLevel Level, EventId EventId, string Message, Exception? Exception);

	private sealed class RecordingLoggerFactory : ILoggerFactory
	{
		public List<LogEntry> Entries { get; } = [];

		public void AddProvider(ILoggerProvider provider) { }

		public ILogger CreateLogger(string categoryName) => new RecordingLogger(this, categoryName);

		public void Dispose() { }

		private sealed class RecordingLogger(RecordingLoggerFactory factory, string category) : ILogger
		{
			public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

			// Above Debug: the filter's "completed" message is not what these tests read.
			public bool IsEnabled(LogLevel logLevel) => logLevel > LogLevel.Debug;

			public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
				Func<TState, Exception?, string> formatter) =>
				factory.Entries.Add(new LogEntry(category, logLevel, eventId, formatter(state, exception), exception));
		}
	}
}
```

In `AspNetCore.Mvc.Tests/ControllerResultTests.cs` (`ControllerResultFilter_Failure_IsLoggedAsOnTheMinimalApiPath`, lines 58-61) replace the three assertions after `Assert.Equal("ResultMiddleware", category);` with:

```csharp
		Assert.Equal(LogLevel.Information, level);
		Assert.Equal(1, eventId.Id);
		Assert.StartsWith("Request GET /orders/42 produced a client failure: NotFound", message, StringComparison.Ordinal);
```

- [ ] **Step 2: Run, expect failure** — `LIBS="AspNetCore.Net/AspNetCore.Net.csproj" TESTS="AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~ResultLogTests"` → FAIL: level Warning instead of Information, the message contains `ada@example.org`, the server failure is Warning without exception, the middleware logs a 404 at Error.

- [ ] **Step 3: Implement**

`AspNetCore.Net/Http/ResultLog.cs`, replace lines 27-68 (class remarks through `LogUnhandledException`) with:

```csharp
/// <remarks>Shared by <see cref="ResultMiddleware"/>, <see cref="ResultEndpointFilter"/> and the MVC result filter
/// (Xpandables.AspNetCore.Mvc). All messages use the <c>"ResultMiddleware"</c> category name. A client failure (4xx) is
/// information, logged without the values of its errors (they carry what the client sent); a server failure (5xx) is an
/// error, logged with its exception.</remarks>
internal static partial class ResultLog
{
	internal const string CategoryName = "ResultMiddleware";

	/// <summary>Logs the failure <paramref name="result"/> answered to the request: a 4xx at Information with its status and
	/// error keys, a 5xx at Error with <paramref name="exception"/>. Any other status is not a failure and is not logged
	/// here.</summary>
	[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1873:Avoid potentially expensive logging", Justification = "The arguments are built under IsEnabled at the level each source-generated method declares; the analyzer does not read the level of a source-generated log method.")]
	internal static void Failure(ILogger logger, HttpContext context, Result result, Exception? exception)
	{
		int status = (int)result.StatusCode;
		if (status >= 500)
		{
			if (logger.IsEnabled(LogLevel.Error))
			{
				LogServerFailure(logger, context.Request.Method, context.Request.Path, result.StatusCode, exception);
			}
		}
		else if (status >= 400 && logger.IsEnabled(LogLevel.Information))
		{
			LogClientFailure(
				logger,
				context.Request.Method,
				context.Request.Path,
				result.StatusCode,
				result.HasErrors ? string.Join(", ", result.Errors.Select(static entry => entry.Key)) : string.Empty);
		}
	}

	[LoggerMessage(
		EventId = 1,
		Level = LogLevel.Information,
		Message = "Request {Method} {Path} produced a client failure: {StatusCode} (error keys: {ErrorKeys})")]
	internal static partial void LogClientFailure(
		ILogger logger,
		string method,
		string path,
		HttpStatusCode statusCode,
		string errorKeys);

	[LoggerMessage(
		EventId = 2,
		Level = LogLevel.Error,
		Message = "Request {Method} {Path} produced a server failure: {StatusCode}")]
	internal static partial void LogServerFailure(
		ILogger logger,
		string method,
		string path,
		HttpStatusCode statusCode,
		Exception? exception);
```

(`LogResultCompleted`, lines 70-78, stays.)

`AspNetCore.Net/Http/ResultEndpointFilter.cs:84` `ResultLog.Failure(_logger, httpContext, result);` → `ResultLog.Failure(_logger, httpContext, result, result.Exception);`.

`AspNetCore.Net/Http/ResultMiddleware.cs`, replace lines 64-76 (the second `catch` block):

```csharp
		catch (Exception exception)
			when (!context.Response.HasStarted)
		{
			Result result = HttpResultContext.ToResult(exception, context);
			ResultLog.Failure(_logger, context, result, exception);

			await ResultFailureWriter
				.WriteAsync(context, result, exception, _problemDetailsService)
				.ConfigureAwait(false);
		}
```

Add `using System.Results;` at the top of `ResultMiddleware.cs` (before `using Microsoft.Extensions.Logging;`).

`AspNetCore.Mvc/Filters/ControllerResultFilter.cs:61` `ResultLog.Failure(loggerFactory.CreateLogger(ResultLog.CategoryName), context.HttpContext, result);` → `ResultLog.Failure(loggerFactory.CreateLogger(ResultLog.CategoryName), context.HttpContext, result, result.Exception);`.

- [ ] **Step 4: Run to green** — `LIBS="AspNetCore.Net/AspNetCore.Net.csproj AspNetCore.Mvc/AspNetCore.Mvc.csproj" TESTS="AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings.

- [ ] **Step 5: Docs** — `AspNetCore.Net/README.md:229-233` (the logging table) becomes:

```markdown
| Event id | Level | Message |
|----------|-------|---------|
| 1 | Information | a request was answered with a client failure (4xx): method, path, status and the error keys, never their values |
| 2 | Error | a request was answered with a server failure (5xx), with its exception (the filter, the middleware) |
| 3 | Debug | a request completed with a successful result (the filter) |
```

and `AspNetCore.Mvc/README.md:79-80` "…logged … as a warning in the `ResultMiddleware` category with the request, the status and the exception or the errors." → "…logged as on the minimal API path, in the `ResultMiddleware` category: a 4xx at Information with its error keys, a 5xx at Error with its exception."

- [ ] **Step 6: Commit**

```bash
git add AspNetCore.Net AspNetCore.Net.Tests AspNetCore.Mvc AspNetCore.Mvc.Tests
git commit -m "AspNetCore.Net: a 4xx is logged at Information without the error values, a 5xx at Error with its exception"
```

---

### Task B.8: Custom validators run after the attribute rules pass, unless marked (B6)

**Files:**
- Create: `System.Validations/AttributeValidator.cs`, `System.Validations/RunsAfterFailedAttributesAttribute.cs`
- Modify: `System.Validations/CompositeValidator.cs:24-34` (remarks), `:51-131` (`Validate`, `ValidateAsync`, `ValidateParallelAsync`)
- Modify: `System.Generators/ValidatorGenerator.Model.cs:52-58` (`ValidatorClassModel`)
- Modify: `System.Generators/ValidatorGenerator.Parser.cs:36` (constant), `:155-168`, `:177-188` (`Replaces`), `:221-231` (`Hand`)
- Modify: `System.Generators/ValidatorGenerator.Emitter.cs:43-49`, `:75`, `:150`, `:176-180`, new method `EmitRunsAfterFailure`
- Modify tests: `System.Validations.Tests/GeneratedRegistrationTests.cs:9-36`, `System.Generators.Tests/ValidatorGeneratorTests.cs:40`
- Create: `System.Validations.Tests/RunsAfterFailedAttributesTests.cs`; new generator tests in `System.Generators.Tests/ValidatorGeneratorTests.cs`
- Snapshot: `System.Validations.Tests/PublicApi/Xpandables.Validations.approved.txt`
- Modify docs: `System.Validations/README.md:80-100,109-111,194-197,342`

**Interfaces:**
- Produces: `public abstract class AttributeValidator<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TArgument> : Validator<TArgument> where TArgument : class, IRequiresValidation` with `public sealed override int Order => int.MinValue;` and `protected internal virtual bool RunsAfterFailure(IValidator<TArgument> validator) => false;`.
- Produces: `public sealed class RunsAfterFailedAttributesAttribute : Attribute` (`[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]`).
- Produces: the generated attribute validator is `internal sealed partial class {ClassName}(IServiceProvider services) : AttributeValidator<T>`; when a validator of `T` registered by the same `AddX{Assembly}Validators()` is marked, a second part overrides `RunsAfterFailure` with `validator is A or B`.
- Produces: `CompositeValidator<T>` — once an `AttributeValidator<T>` reported errors, a later validator runs only when that attribute validator's `RunsAfterFailure(validator)` is `true`; in parallel mode the attribute validators run first, then the others together.

- [ ] **Step 1: Write the failing tests**

`System.Validations.Tests/RunsAfterFailedAttributesTests.cs` (license header, then):

```csharp
using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;

namespace System.Validations.Tests;

/// <summary>B6: a custom validator runs once the attribute rules pass, unless it is marked [RunsAfterFailedAttributes].</summary>
public sealed class RunsAfterFailedAttributesTests
{
	[Fact] // defect: a custom validator ran after [Required] failed, on the missing member
	public void CustomValidator_DoesNotRun_WhenTheAttributesFailed()
	{
		using ServiceProvider provider = new ServiceCollection().AddXSystemValidationsTestsValidators().BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();
		IValidator validator = scope.ServiceProvider.GetRequiredService<IValidatorProvider>().GetRequiredValidator(typeof(Signup));

		IReadOnlyCollection<ValidationResult> invalid = validator.Validate(new Signup { Email = null });
		IReadOnlyCollection<ValidationResult> valid = validator.Validate(new Signup { Email = "taken@example.org" });

		Assert.Equal(2, invalid.Count);
		Assert.Contains(invalid, static r => r.ErrorMessage == "The Email field is required.");
		Assert.Contains(invalid, static r => r.ErrorMessage == "audited");
		Assert.DoesNotContain(invalid, static r => r.ErrorMessage == "The rule ran on a missing email.");
		Assert.Equal(2, valid.Count);
		Assert.Contains(valid, static r => r.ErrorMessage == "The email is taken.");
		Assert.Contains(valid, static r => r.ErrorMessage == "audited");
	}

	[Fact]
	public async Task Parallel_CustomValidator_DoesNotRun_WhenTheAttributesFailed()
	{
		using ServiceProvider provider = new ServiceCollection().AddXSystemValidationsTestsValidators().BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();
		CompositeValidator<Signup> composite = new(scope.ServiceProvider.GetServices<IValidator<Signup>>(), enableParallelValidation: true);

		IReadOnlyCollection<ValidationResult> invalid = await composite.ValidateAsync(new Signup { Email = null });
		IReadOnlyCollection<ValidationResult> valid = await composite.ValidateAsync(new Signup { Email = "taken@example.org" });

		Assert.Equal(2, invalid.Count);
		Assert.Equal("The Email field is required.", invalid.First().ErrorMessage);
		Assert.DoesNotContain(invalid, static r => r.ErrorMessage == "The rule ran on a missing email.");
		Assert.Equal(2, valid.Count);
	}

	public sealed class Signup : IRequiresValidation
	{
		[Required] public string? Email { get; set; }
	}

	public sealed class SignupRules : Validator<Signup>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(Signup instance) =>
			instance.Email is null ? [new ValidationResult("The rule ran on a missing email.")]
			: instance.Email == "taken@example.org" ? [new ValidationResult("The email is taken.", [nameof(Signup.Email)])]
			: [];
	}

	[RunsAfterFailedAttributes]
	public sealed class SignupAudit : Validator<Signup>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(Signup instance) => [new ValidationResult("audited")];
	}
}
```

`System.Validations.Tests/GeneratedRegistrationTests.cs`: replace the bodies' validation lines (lines 15-19 and 32-35):

```csharp
		IValidator validator = scope.ServiceProvider.GetRequiredService<IValidatorProvider>().GetRequiredValidator(typeof(Ticket));

		Assert.Contains(validator.Validate(new Ticket { Seat = null, Row = 1 }), r => r.MemberNames.Contains(nameof(Ticket.Seat)));   // [Required], generated
		Assert.Contains(validator.Validate(new Ticket { Seat = "A1", Row = 0 }), r => r.MemberNames.Contains(nameof(Ticket.Row)));    // TicketRule, custom, once the attributes pass
```

and

```csharp
		ICompositeValidator<Ticket> composite = scope.ServiceProvider.GetRequiredService<ICompositeValidator<Ticket>>();

		Assert.Single(composite.Validate(new Ticket { Seat = null, Row = 1 }));   // the attribute validator, once
		Assert.Single(composite.Validate(new Ticket { Seat = "A1", Row = 0 }));   // TicketRule, once
```

`System.Generators.Tests/ValidatorGeneratorTests.cs:40` — the expected declaration becomes `"internal sealed partial class App_OrderAttributeValidator(global::System.IServiceProvider services) : global::System.ComponentModel.DataAnnotations.AttributeValidator<global::App.Order>",`. Add, after `Registration_RegistersEveryValidatorAndAttributeValidator`:

```csharp
	[Fact] // B6: the mark is compiled into the attribute validator, no reflection at run time
	public void MarkedValidator_IsRecognizedByTheAttributeValidator()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}

			[RunsAfterFailedAttributes]
			public sealed class OrderAudit : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}

			public sealed class OrderRule : Validator<Order>
			{
				public override IReadOnlyCollection<ValidationResult> Validate(Order instance) => [];
			}
			""", "App");

		AssertClean(run);
		Assert.Contains(
			"protected override bool RunsAfterFailure(global::System.ComponentModel.DataAnnotations.IValidator<global::App.Order> validator) =>",
			run.Output,
			StringComparison.Ordinal);
		Assert.Contains("validator is global::App.OrderAudit;", run.Output, StringComparison.Ordinal);
		Assert.DoesNotContain("global::App.OrderRule;", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void WithoutMarkedValidator_NoOverrideIsGenerated()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required] public string? Name { get; set; }
			}
			""", "App");

		AssertClean(run);
		Assert.DoesNotContain("RunsAfterFailure", run.Output, StringComparison.Ordinal);
	}
```

- [ ] **Step 2: Run, expect failure**

`LIBS="System.Validations/System.Validations.csproj System.Generators/System.Generators.csproj" TESTS="System.Validations.Tests/System.Validations.Tests.csproj System.Generators.Tests/System.Generators.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → FAIL: `error CS0246: RunsAfterFailedAttributes` in `System.Validations.Tests` (and the generator test fails on the class declaration).

- [ ] **Step 3: Implement**

`System.Validations/RunsAfterFailedAttributesAttribute.cs` (license header, then):

```csharp
namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// Marks a validator that runs even when the generated attribute validator of its type reported errors. By default, the
/// custom validators of a type run only once its DataAnnotations rules pass: a rule that reads a member the attributes
/// require never sees it missing, and a failed request is not answered with a cascade of follow-up errors.
/// </summary>
/// <remarks>The attribute is inherited. It is read at compile time, by the generated attribute validator of the type: the
/// validator must be one that <c>AddX{Assembly}Validators()</c> of the type's assembly registers. A validator of another
/// assembly, a generic validator closed by hand, or one excluded from registration is not recognized, and does not run
/// after failed attributes.</remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class RunsAfterFailedAttributesAttribute : Attribute;
```

`System.Validations/AttributeValidator.cs` (license header, then):

```csharp
using System.Diagnostics.CodeAnalysis;

namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// The base of the validators Xpandables.Generators writes for the DataAnnotations rules of a type: they run first, and
/// when they report errors, <see cref="CompositeValidator{TArgument}"/> runs only the validators marked
/// <see cref="RunsAfterFailedAttributesAttribute"/>.
/// </summary>
/// <typeparam name="TArgument">The validated type.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class AttributeValidator<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TArgument> : Validator<TArgument>
	where TArgument : class, IRequiresValidation
{
	/// <summary>The attribute rules run first, as <c>Validator.TryValidateObject</c>'s callers expect, whatever the order in
	/// which the validators were registered.</summary>
	public sealed override int Order => int.MinValue;

	/// <summary>Whether <paramref name="validator"/> runs when this validator reported errors: it is marked
	/// <see cref="RunsAfterFailedAttributesAttribute"/>. The generated code overrides it with type tests.</summary>
	/// <param name="validator">A validator of the same type, registered after this one.</param>
	/// <returns><see langword="true"/> when <paramref name="validator"/> runs after failed attributes.</returns>
	protected internal virtual bool RunsAfterFailure(IValidator<TArgument> validator) => false;
}
```

`System.Validations/CompositeValidator.cs`: in the class remarks, after the second `<para>` (line 31), add:

```csharp
/// <para>The generated attribute validator of the type (an <see cref="AttributeValidator{TArgument}"/>) runs first; when it
/// reports errors, the other validators run only when marked <see cref="RunsAfterFailedAttributesAttribute"/>. In parallel
/// mode, the attribute validator runs first, then the others together.</para>
```

Replace lines 51-131 (`Validate`, `ValidateAsync`, `ValidateParallelAsync`) with:

```csharp
	/// <inheritdoc/>
	public override IReadOnlyCollection<ValidationResult> Validate(TArgument instance)
	{
		ArgumentNullException.ThrowIfNull(instance);
		ThrowIfNoValidator();

		List<ValidationResult>? failures = null;
		AttributeValidator<TArgument>? failedAttributes = null;
		foreach (IValidator<TArgument> validator in _validators)
		{
			if (failedAttributes is not null && !failedAttributes.RunsAfterFailure(validator))
			{
				continue;
			}

			IReadOnlyCollection<ValidationResult> result = validator.Validate(instance);
			if (result.Count > 0)
			{
				(failures ??= []).AddRange(result);
				failedAttributes ??= validator as AttributeValidator<TArgument>;
			}
		}

		return failures is null ? Array.Empty<ValidationResult>() : failures;
	}

	/// <inheritdoc/>
	public override async ValueTask<IReadOnlyCollection<ValidationResult>> ValidateAsync(
		TArgument instance,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(instance);
		ThrowIfNoValidator();

		if (_enableParallelValidation)
		{
			return await ValidateParallelAsync(instance, cancellationToken).ConfigureAwait(false);
		}

		List<ValidationResult>? failures = null;
		AttributeValidator<TArgument>? failedAttributes = null;
		foreach (IValidator<TArgument> validator in _validators)
		{
			// Checked between validators as well as inside them: a sequential chain should stop at
			// the next boundary rather than run every remaining validator after cancellation.
			cancellationToken.ThrowIfCancellationRequested();

			if (failedAttributes is not null && !failedAttributes.RunsAfterFailure(validator))
			{
				continue;
			}

			IReadOnlyCollection<ValidationResult> result = await validator
				.ValidateAsync(instance, cancellationToken)
				.ConfigureAwait(false);

			if (result.Count > 0)
			{
				(failures ??= []).AddRange(result);
				failedAttributes ??= validator as AttributeValidator<TArgument>;
			}
		}

		return failures is null ? Array.Empty<ValidationResult>() : failures;
	}

	// The attribute validators first, whose failure decides which others run; then the others together.
	private async ValueTask<IReadOnlyCollection<ValidationResult>> ValidateParallelAsync(
		TArgument instance,
		CancellationToken cancellationToken)
	{
		List<ValidationResult>? failures = null;
		AttributeValidator<TArgument>? failedAttributes = null;
		foreach (IValidator<TArgument> validator in _validators)
		{
			if (validator is AttributeValidator<TArgument> attributes)
			{
				IReadOnlyCollection<ValidationResult> result = await attributes.ValidateAsync(instance, cancellationToken).ConfigureAwait(false);
				if (result.Count > 0)
				{
					(failures ??= []).AddRange(result);
					failedAttributes ??= attributes;
				}
			}
		}

		Task<IReadOnlyCollection<ValidationResult>>[] tasks = [.. _validators
			.Where(validator => validator is not AttributeValidator<TArgument>
				&& (failedAttributes is null || failedAttributes.RunsAfterFailure(validator)))
			.Select(validator => validator.ValidateAsync(instance, cancellationToken).AsTask())];

		foreach (IReadOnlyCollection<ValidationResult> result in await Task.WhenAll(tasks).ConfigureAwait(false))
		{
			if (result.Count > 0)
			{
				(failures ??= []).AddRange(result);
			}
		}

		return failures is null ? Array.Empty<ValidationResult>() : failures;
	}
```

`System.Generators/ValidatorGenerator.Model.cs`, replace lines 52-58:

```csharp
	/// <summary>A validator class, for one validated type it implements <c>IValidator&lt;T&gt;</c> for.</summary>
	/// <param name="Argument">The validated type (<c>global::…</c>).</param>
	/// <param name="Implementation">The validator class (<c>global::…</c>).</param>
	/// <param name="SuppressedIds">The ids references to both raise (see <c>Usage.SuppressedIds</c>).</param>
	/// <param name="ReplacesAttributes">Whether the validator is marked <c>[ReplacesAttributeValidation]</c>.</param>
	/// <param name="Registered">Whether <c>AddX{Assembly}Validators()</c> registers the validator (false for one excluded from registration, which only tells that the type is validated).</param>
	/// <param name="RunsAfterFailedAttributes">Whether the validator is marked <c>[RunsAfterFailedAttributes]</c>.</param>
	private sealed record ValidatorClassModel(string Argument, string Implementation, EquatableArray<string> SuppressedIds, bool ReplacesAttributes, bool Registered, bool RunsAfterFailedAttributes);
```

`System.Generators/ValidatorGenerator.Parser.cs`: after line 36 add

```csharp
		private const string RunsAfterFailedAttributesName = "System.ComponentModel.DataAnnotations.RunsAfterFailedAttributesAttribute";
```

Replace lines 157-166 (`string implementation = …` through the `foreach` that adds the models):

```csharp
						string implementation = type.ToDisplayString(NameFormat);
						bool replaces = Marked(type, ReplacesAttributeValidationName);
						bool runsAfter = Marked(type, RunsAfterFailedAttributesName);
						foreach (INamedTypeSymbol contract in contracts)
						{
							validators.Add(new ValidatorClassModel(
								contract.TypeArguments[0].ToDisplayString(NameFormat),
								implementation,
								Usage.SuppressedIds(type).Items.Concat(Usage.SuppressedIds(contract.TypeArguments[0]).Items).ToEquatableArray(),
								replaces,
								Registered: true,
								RunsAfterFailedAttributes: runsAfter));
						}
```

Replace lines 177-188 (`Replaces`):

```csharp
		/// <summary>Whether <paramref name="type"/> or a base class carries the attribute <paramref name="attributeName"/>
		/// (both marks of a validator are inherited).</summary>
		private static bool Marked(INamedTypeSymbol type, string attributeName)
		{
			for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
			{
				if (current.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString() == attributeName))
				{
					return true;
				}
			}

			return false;
		}
```

In `Hand` (lines 221-231) replace `bool replaces = Replaces(type);` with `bool replaces = Marked(type, ReplacesAttributeValidationName);` and the model creation with:

```csharp
			return contracts.Select(contract => new ValidatorClassModel(
				contract.TypeArguments[0].ToDisplayString(NameFormat),
				implementation,
				default,
				ReplacesAttributes: replaces,
				Registered: false,
				RunsAfterFailedAttributes: false));
```

(a validator registered by hand is not recognized: see the attribute's remarks.)

`System.Generators/ValidatorGenerator.Emitter.cs`:
- line 75: `new ValidatorClassModel(validated.FullName, $"global::System.ComponentModel.DataAnnotations.Generated.{validated.ClassName}", validated.SuppressedIds, false, true)` → append `, false` before `)`.
- after the `HasContracts` check (after line 48) insert `EmitRunsAfterFailure(context, types);`.
- line 150: `source.AppendLine($"internal sealed class {type.ClassName}(global::System.IServiceProvider services) : {DataAnnotations}.Validator<{type.FullName}>");` → `source.AppendLine($"internal sealed partial class {type.ClassName}(global::System.IServiceProvider services) : {DataAnnotations}.AttributeValidator<{type.FullName}>");`.
- delete lines 176-180 (the `Order` override and the blank line before it: the base class seals `Order`).
- add, before `private static string Write(ValidatedTypeModel type)` (line 136):

```csharp
		/// <summary>The second part of each generated attribute validator whose type has validators marked
		/// <c>[RunsAfterFailedAttributes]</c> among those <c>AddX{Assembly}Validators()</c> registers: the mark, as type tests.</summary>
		private static void EmitRunsAfterFailure(SourceProductionContext context, ImmutableArray<TypeModel> types)
		{
			ILookup<string, ValidatorClassModel> marked = types
				.SelectMany(static type => type.Validators.Items)
				.Where(static validator => validator.RunsAfterFailedAttributes && validator.Registered)
				.ToLookup(static validator => validator.Argument, StringComparer.Ordinal);

			foreach (ValidatedTypeModel validated in types.Select(static type => type.Validated).OfType<ValidatedTypeModel>())
			{
				ValidatorClassModel[] validators = [.. marked[validated.FullName]];
				if (validators.Length == 0)
				{
					continue;
				}

				string[] implementations = [.. validators
					.Select(static validator => validator.Implementation)
					.Distinct(StringComparer.Ordinal)
					.OrderBy(static implementation => implementation, StringComparer.Ordinal)];

				StringBuilder source = new();
				source.Append(GeneratedText.Header(validators
					.SelectMany(static validator => validator.SuppressedIds.Items)
					.Concat(validated.SuppressedIds.Items)));
				source.AppendLine();
				source.AppendLine("namespace System.ComponentModel.DataAnnotations.Generated;");
				source.AppendLine();
				source.AppendLine($"internal sealed partial class {validated.ClassName}");
				source.AppendLine("{");
				source.AppendLine("\t/// <inheritdoc/>");
				source.AppendLine($"\tprotected override bool RunsAfterFailure({DataAnnotations}.IValidator<{validated.FullName}> validator) =>");
				source.AppendLine($"\t\tvalidator is {string.Join(" or ", implementations)};");
				source.AppendLine("}");

				context.AddSource($"{validated.ClassName}.RunsAfterFailure.g.cs", SourceText.From(GeneratedText.Crlf(source.ToString()), Encoding.UTF8));
			}
		}

```

- [ ] **Step 4: Run to green**

`LIBS="System.Validations/System.Validations.csproj System.Generators/System.Generators.csproj AspNetCore.Net/AspNetCore.Net.csproj" TESTS="System.Validations.Tests/System.Validations.Tests.csproj System.Generators.Tests/System.Generators.Tests.csproj AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → every test passes except `PublicApi_MatchesTheApprovedSnapshot`, which writes `System.Validations.Tests/PublicApi/Xpandables.Validations.received.txt`. Review the difference (`git diff --no-index System.Validations.Tests/PublicApi/Xpandables.Validations.approved.txt System.Validations.Tests/PublicApi/Xpandables.Validations.received.txt`): it must add exactly `AttributeValidator<TArgument>` (its `Order` and `RunsAfterFailure`, plus its `[EditorBrowsable(Never)]` line) and `RunsAfterFailedAttributesAttribute`. Then `cp System.Validations.Tests/PublicApi/Xpandables.Validations.received.txt System.Validations.Tests/PublicApi/Xpandables.Validations.approved.txt && rm System.Validations.Tests/PublicApi/Xpandables.Validations.received.txt`, and run the command again → PASS, 0 warnings.

- [ ] **Step 5: Docs** — `System.Validations/README.md`:
- line 82-85 ("### Composite Validator", first paragraph), replace "…the generated attribute validator and your custom validators all run, whichever path…" with "…the generated attribute validator runs first, and your custom validators run once the attribute rules pass, whichever path…".
- after the bullet ending "`Validate` stays sequential." (line 98) add: "- When the generated attribute validator reports errors, the custom validators do not run (a rule never sees a member its attributes require missing, and a client is not answered with a cascade of follow-up errors), except those marked `[RunsAfterFailedAttributes]`. In parallel mode the attribute validator runs first, then the others together."
- after the `[ReplacesAttributeValidation]` paragraph (line 111) add: "A validator marked `[RunsAfterFailedAttributes]` (inherited) runs even when the attribute rules failed. The mark is compiled into the generated attribute validator: it applies to the validators `AddX{Assembly}Validators()` of the type's assembly registers, not to one of another assembly, a generic validator closed by hand, or one excluded from registration."
- line 342 (namespaces table): add `AttributeValidator<T>` (for the generated code) and `RunsAfterFailedAttributesAttribute` after `ReplacesAttributeValidationAttribute`.

- [ ] **Step 6: Commit**

```bash
git add System.Validations System.Validations.Tests System.Generators System.Generators.Tests
git commit -m "System.Validations: custom validators run once the generated attribute validator passes, unless marked [RunsAfterFailedAttributes] (compiled by the generator)"
```

---

### Task B.9: Validation error keys are JSON names (B6)

**Files:**
- Modify: `System.Net/Collections/ValidationResultExtensions.cs:17-95`
- Modify: `System.Net/Results/ResultExtensions.cs:36-89` (`ToResult(IEnumerable<ValidationResult>)`, `ToResult(ValidationException)`)
- Modify: `System.Validations/GeneratedValidation.cs` (new member `Rename`)
- Modify: `System.Generators/ValidatorGenerator.Model.cs:42-50` (`ValidatedTypeModel`), new record `JsonNameModel`
- Modify: `System.Generators/ValidatorGenerator.Parser.cs` (constant, `Validated` collects JSON names, new helper `JsonName`)
- Modify: `System.Generators/ValidatorGenerator.Emitter.cs` (`Write`, `ReturnIfErrors`)
- Modify: `AspNetCore.Net/Http/HttpResultContext.cs` (new `NamingPolicy`, `DeclaredNamePolicy`; `ValidationException` branch of `ToResult`)
- Modify: `AspNetCore.Net/Http/ResultEndpointValidator.cs:17-19` (usings), `:59-148`
- Modify tests: `AspNetCore.Net.Tests/AspNetCoreCorrectnessTests.cs:403`, `AspNetCore.Net.Tests/EndpointValidatorPassTests.cs:87`, `Samples/Social.Api.Tests/AccountTests.cs:56`
- Create: `System.Net.Tests/ValidationKeyTests.cs`, `System.Validations.Tests/JsonMemberNameTests.cs`; new tests in `System.Generators.Tests/ValidatorGeneratorTests.cs` and `AspNetCore.Net.Tests/ResultHardeningTests.cs`
- Snapshot: `System.Validations.Tests/PublicApi/Xpandables.Validations.approved.txt` (`GeneratedValidation.Rename`)
- Modify docs: `System.Net/README.md` (Validation exceptions section), `System.Validations/README.md` (new "### Error keys"), `AspNetCore.Net/README.md` (validation keys)

**Interfaces:**
- Produces: `public static ElementCollection ToElementCollection(this ValidationResult validationResult, JsonNamingPolicy? namingPolicy = null)` and `public static ElementCollection ToElementCollection(this IEnumerable<ValidationResult> source, JsonNamingPolicy? namingPolicy = null)` — each member name becomes a key: a JSON path `$.name` is kept as written after `$.`; `$` and other `$…` names are kept; any other is a member path whose names (`.` separated, `[i]` kept) go through `namingPolicy`, `null` meaning `JsonNamingPolicy.CamelCase`.
- Produces: `public static Result ToResult(this IEnumerable<ValidationResult> validations, JsonNamingPolicy? namingPolicy = null)`, `public static Result ToResult(this ValidationException exception, JsonNamingPolicy? namingPolicy = null)`.
- Produces: `public static IReadOnlyCollection<ValidationResult> GeneratedValidation.Rename(ICollection<ValidationResult>? errors, Func<string, string> memberName)`.
- Produces: the generated attribute validator of a type with `[JsonPropertyName]` properties names those members `$.json_name` (attribute errors and `IValidatableObject` results).
- Produces: `internal static JsonNamingPolicy? HttpResultContext.NamingPolicy(HttpContext context)` — the `PropertyNamingPolicy` of the registered `Microsoft.AspNetCore.Http.Json.JsonOptions` (camelCase by default); its `null` policy keeps the declared names; `null` (camelCase) when no options are registered.

- [ ] **Step 1: Write the failing tests**

`System.Net.Tests/ValidationKeyTests.cs` (license header, then):

```csharp
using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Results;
using System.Text.Json;

namespace System.Tests;

/// <summary>B6: validation error keys are the JSON names the client sent.</summary>
public sealed class ValidationKeyTests
{
	[Theory] // defect: keys were CLR names
	[InlineData("Name", "name")]
	[InlineData("BirthDate", "birthDate")]
	[InlineData("Address.Street", "address.street")]
	[InlineData("Lines[0].Quantity", "lines[0].quantity")]
	[InlineData("Lines[0][1]", "lines[0][1]")]
	[InlineData("$.order_reference", "order_reference")]
	[InlineData("$", "$")]
	public void Keys_AreJsonNames_CamelCaseByDefault(string member, string key)
	{
		ElementEntry entry = Assert.Single(new ValidationResult("invalid", [member]).ToElementCollection());

		Assert.Equal(key, entry.Key);
	}

	[Fact]
	public void Keys_FollowTheGivenPolicy()
	{
		ElementCollection errors = new[] { new ValidationResult("invalid", ["BirthDate", "Lines[2].UnitPrice"]) }
			.ToElementCollection(JsonNamingPolicy.SnakeCaseLower);

		Assert.Equal(["birth_date", "lines[2].unit_price"], errors.Select(static entry => entry.Key));
	}

	[Fact] // a [JsonPropertyName] name, written as a JSON path by the generated validator, is not converted again
	public void JsonPath_IsNotConverted()
	{
		ElementEntry entry = Assert.Single(new ValidationResult("invalid", ["$.FirstName"]).ToElementCollection(JsonNamingPolicy.SnakeCaseLower));

		Assert.Equal("FirstName", entry.Key);
	}

	[Fact]
	public void ToResult_UsesThePolicy()
	{
		Result result = new[] { new ValidationResult("required", ["CustomerName"]) }.ToResult(JsonNamingPolicy.KebabCaseLower);

		Assert.True(result.Errors.ContainsKey("customer-name"));
	}
}
```

`System.Validations.Tests/JsonMemberNameTests.cs` (license header, then):

```csharp
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

using Microsoft.Extensions.DependencyInjection;

namespace System.Validations.Tests;

/// <summary>B6: the generated validator names a [JsonPropertyName] member by its JSON path, which no naming policy converts.</summary>
public sealed class JsonMemberNameTests
{
	[Fact]
	public void AttributeErrors_NameAJsonNamedMemberByItsJsonPath()
	{
		IReadOnlyCollection<ValidationResult> results = Validator().Validate(new Shipment());

		Assert.Equal(["$.tracking_ref", "Carrier"], results.SelectMany(static result => result.MemberNames));
	}

	[Fact]
	public void ValidatableObjectResults_AreRenamedToo()
	{
		IReadOnlyCollection<ValidationResult> results = Validator().Validate(new Shipment { Reference = "R1", Carrier = "C", Weight = -1 });

		Assert.Equal(["$.weight_kg", "$.tracking_ref"], Assert.Single(results).MemberNames);
	}

	private static IValidator Validator()
	{
		ServiceProvider provider = new ServiceCollection().AddXSystemValidationsTestsValidators().BuildServiceProvider();
		return provider.CreateScope().ServiceProvider.GetRequiredService<IValidatorProvider>().GetRequiredValidator(typeof(Shipment));
	}

	public sealed class Shipment : IRequiresValidation, IValidatableObject
	{
		[Required, JsonPropertyName("tracking_ref")] public string? Reference { get; set; }

		[Required] public string? Carrier { get; set; }

		[JsonPropertyName("weight_kg")] public decimal Weight { get; set; }

		public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
		{
			if (Weight < 0)
			{
				yield return new ValidationResult("The weight must be positive.", [nameof(Weight), nameof(Reference)]);
			}
		}
	}
}
```

Append to `System.Generators.Tests/ValidatorGeneratorTests.cs` (after the tests added by B.8):

```csharp
	[Fact] // B6: a [JsonPropertyName] member is named by its JSON path
	public void JsonNamedProperty_IsRenamedToItsJsonPath()
	{
		GeneratorRun run = Run(Usings + """
			using System.Text.Json.Serialization;

			namespace App;

			public sealed class Order : IRequiresValidation
			{
				[Required, JsonPropertyName("order_reference")] public string? Reference { get; set; }
				[Required] public string? Customer { get; set; }
			}
			""", "App");

		AssertClean(run);
		Assert.Contains("\"Reference\" => \"$.order_reference\",", run.Output, StringComparison.Ordinal);
		Assert.Contains("global::System.ComponentModel.DataAnnotations.GeneratedValidation.Rename(errors, MemberName)", run.Output, StringComparison.Ordinal);
		Assert.DoesNotContain("\"Customer\" =>", run.Output, StringComparison.Ordinal);
	}
```

Append to `ResultHardeningTests` (add `using System.ComponentModel.DataAnnotations;` and `using System.Text.Json.Serialization;` to its usings):

```csharp
	[Fact] // B6: the keys are the JSON names the client sent, a [JsonPropertyName] winning
	public async Task Validator_ErrorKeys_AreTheJsonNames()
	{
		DefaultHttpContext context = Context(services => services.AddXAspNetCoreNetTestsValidators().AddXValidatorProvider());
		ResultEndpointValidator sut = new(context.RequestServices.GetRequiredService<IValidatorProvider>());

		object? outcome = await sut.ValidateAsync(
			new DefaultEndpointFilterInvocationContext(context, new JsonNamedOrder()),
			static _ => ValueTask.FromResult<object?>("endpoint"));
		await Assert.IsAssignableFrom<IResult>(outcome).ExecuteAsync(context);

		string body = await BodyAsync(context);
		Assert.Contains("\"order_reference\":[", body, StringComparison.Ordinal);
		Assert.Contains("\"customerName\":[", body, StringComparison.Ordinal);
		Assert.Contains("\"lines[0].quantity\":[", body, StringComparison.Ordinal);
	}

	[Theory] // the mediator's validation exception answers with the same keys; a null policy keeps the declared names
	[InlineData(true, "customerName")]
	[InlineData(false, "CustomerName")]
	public async Task Middleware_ValidationException_KeysFollowTheJsonOptions(bool camelCase, string key)
	{
		DefaultHttpContext context = Context(services => services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(options =>
		{
			if (!camelCase)
			{
				options.SerializerOptions.PropertyNamingPolicy = null;
			}
		}));

		await MiddlewareAsync(context, _ => throw new MultipleValidationException([new ValidationResult("required", ["CustomerName"])]));

		Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
		Assert.Contains($"\"{key}\":[", await BodyAsync(context), StringComparison.Ordinal);
	}

	public sealed record JsonNamedOrder : IRequiresValidation
	{
		[Required, JsonPropertyName("order_reference")] public string? Reference { get; init; }

		[Required] public string? CustomerName { get; init; }
	}

	[RunsAfterFailedAttributes]
	public sealed class JsonNamedOrderLines : Validator<JsonNamedOrder>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(JsonNamedOrder instance) =>
			[new ValidationResult("The quantity must be positive.", ["Lines[0].Quantity"])];
	}
```

- [ ] **Step 2: Run, expect failure**

`LIBS="System.Net/System.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~ValidationKeyTests"` → FAIL: `error CS1501` (no `ToElementCollection` overload takes 2 arguments).

- [ ] **Step 3: Implement**

`System.Net/Collections/ValidationResultExtensions.cs`, replace lines 17-95 with:

```csharp
using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.Json;

namespace System.Collections;

/// <summary>
/// Provides extension methods for converting <see cref="ValidationResult"/> instances to <see
/// cref="ElementCollection"/> objects keyed by the JSON names of the members.
/// </summary>
/// <remarks>A member name becomes a key: a JSON path (<c>$.json_name</c>, which the generated attribute validator writes for
/// a property with <c>[JsonPropertyName]</c>) is kept as written after <c>$.</c>; <see cref="ObjectLevelKey"/> and any other
/// name starting with <c>$</c> are kept; any other name is a member path whose names go through the naming policy, its
/// <c>.</c> separators and <c>[i]</c> indexes kept (<c>Lines[0].Quantity</c> → <c>lines[0].quantity</c>).</remarks>
public static class ValidationResultExtensions
{
	/// <summary>
	/// Creates an <see cref="ElementCollection"/> containing entries for each member name associated with the
	/// current validation result error.
	/// </summary>
	/// <remarks>An error that names no member (an <see cref="IValidatableObject"/> rule across several
	/// properties, for instance) is kept under <see cref="ObjectLevelKey"/>, so no error message is lost.</remarks>
	/// <param name="validationResult">The validation result.</param>
	/// <param name="namingPolicy">The policy of the member names; <see langword="null"/> applies
	/// <see cref="JsonNamingPolicy.CamelCase"/>, the ASP.NET Core web default.</param>
	/// <returns>An <see cref="ElementCollection"/> containing one entry for each member name with the associated
	/// error message, or one entry under <see cref="ObjectLevelKey"/> when no member is named. Returns an empty
	/// collection if the error message is null.</returns>
	public static ElementCollection ToElementCollection(this ValidationResult validationResult, JsonNamingPolicy? namingPolicy = null)
	{
		ArgumentNullException.ThrowIfNull(validationResult);

		ElementEntry[] entries = [.. ToEntries(validationResult, namingPolicy ?? JsonNamingPolicy.CamelCase)];

		return entries.Length == 0
			? []
			: ElementCollection.With(entries);
	}

	/// <summary>
	/// Converts a sequence of <see cref="ValidationResult"/> instances to an <see cref="ElementCollection"/>.
	/// </summary>
	/// <remarks>Errors that name no member are kept under <see cref="ObjectLevelKey"/>.</remarks>
	/// <param name="source">The validation results.</param>
	/// <param name="namingPolicy">The policy of the member names; <see langword="null"/> applies
	/// <see cref="JsonNamingPolicy.CamelCase"/>, the ASP.NET Core web default.</param>
	/// <returns>An <see cref="ElementCollection"/> containing entries for all member names and error messages from the
	/// source validation results. Returns an empty collection if the source is empty or contains no
	/// valid entries.</returns>
	public static ElementCollection ToElementCollection(this IEnumerable<ValidationResult> source, JsonNamingPolicy? namingPolicy = null)
	{
		ArgumentNullException.ThrowIfNull(source);

		JsonNamingPolicy policy = namingPolicy ?? JsonNamingPolicy.CamelCase;
		ElementEntry[] entries = [.. source
				.Where(s => s is not null)
				.SelectMany(result => ToEntries(result, policy))];

		return entries.Length == 0
			? []
			: ElementCollection.With(entries);
	}

	/// <summary>
	/// The key under which an error that names no member is kept: <c>$</c>, the root of the validated object, as
	/// System.Text.Json and ASP.NET Core name it in their own errors.
	/// </summary>
	public const string ObjectLevelKey = "$";

	private static IEnumerable<ElementEntry> ToEntries(ValidationResult validationResult, JsonNamingPolicy namingPolicy)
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
				yield return new ElementEntry(Key(member, namingPolicy), message);
			}
		}

		if (!named)
		{
			yield return new ElementEntry(ObjectLevelKey, message);
		}
	}

	/// <summary>The key of <paramref name="member"/>: see the remarks of the class.</summary>
	private static string Key(string member, JsonNamingPolicy namingPolicy)
	{
		if (member.StartsWith("$.", StringComparison.Ordinal))
		{
			return member[2..];
		}

		if (member.StartsWith('$'))
		{
			return member;
		}

		if (member.AsSpan().IndexOfAny('.', '[') < 0)
		{
			return namingPolicy.ConvertName(member);
		}

		StringBuilder key = new(member.Length);
		int start = 0;
		for (int index = 0; index <= member.Length; index++)
		{
			if (index < member.Length && member[index] is not ('.' or '['))
			{
				continue;
			}

			if (index > start)
			{
				key.Append(namingPolicy.ConvertName(member[start..index]));
			}

			if (index == member.Length)
			{
				break;
			}

			if (member[index] == '[')
			{
				int close = member.IndexOf(']', index);
				if (close < 0)
				{
					// Not an index: the rest is kept as written.
					return key.Append(member, index, member.Length - index).ToString();
				}

				key.Append(member, index, close - index + 1);
				index = close;
			}
			else
			{
				key.Append('.');
			}

			start = index + 1;
		}

		return key.ToString();
	}
}
```

`System.Net/Results/ResultExtensions.cs`: replace `ToResult(this IEnumerable<ValidationResult> validations)` (lines 36-59) with:

```csharp
	/// <summary>
	/// Converts a collection of validation results into a structured Result object that represents a bad request.
	/// </summary>
	/// <remarks>Throws an ArgumentNullException if the validations parameter is null and an
	/// ArgumentOutOfRangeException if the collection is empty. The error keys are the JSON names of the members (see
	/// <see cref="ValidationResultExtensions"/>).</remarks>
	/// <param name="validations">The validation results.</param>
	/// <param name="namingPolicy">The policy of the member names; <see langword="null"/> applies
	/// <see cref="JsonNamingPolicy.CamelCase"/>, the ASP.NET Core web default.</param>
	/// <returns>A failed result (400) carrying the validation errors.</returns>
	public static Result ToResult(this IEnumerable<ValidationResult> validations, JsonNamingPolicy? namingPolicy = null)
	{
		ArgumentNullException.ThrowIfNull(validations);
		if (!validations.Any())
		{
			throw new ArgumentOutOfRangeException(nameof(validations), "Validations cannot be empty.");
		}

		var elements = validations.ToElementCollection(namingPolicy);
		return Result
			.Failure()
			.WithTitle(ValidationErrorsTitle)
			.WithDetail(HttpStatusCode.BadRequest.Detail)
			.WithErrors(elements);
	}
```

and in `ToResult(this ValidationException exception)` (lines 61-89): the signature becomes `public static Result ToResult(this ValidationException exception, JsonNamingPolicy? namingPolicy = null)` (add `/// <param name="namingPolicy">The policy of the member names; <see langword="null"/> applies <see cref="JsonNamingPolicy.CamelCase"/>.</param>`), line 76 becomes `return multiEx.ValidationResults.ToResult(namingPolicy);` and line 82 `var elements = exception.ValidationResult.ToElementCollection(namingPolicy);`.

`System.Validations/GeneratedValidation.cs`, insert before the `Localized` helper (line 74):

```csharp
	/// <summary>The results with each member name passed through <paramref name="memberName"/>: the generated validator of a
	/// type with <c>[JsonPropertyName]</c> properties names them by their JSON path (<c>$.json_name</c>).</summary>
	public static IReadOnlyCollection<ValidationResult> Rename(ICollection<ValidationResult>? errors, Func<string, string> memberName)
	{
		ArgumentNullException.ThrowIfNull(memberName);

		if (errors is null)
		{
			return [];
		}

		List<ValidationResult> renamed = new(errors.Count);
		foreach (ValidationResult error in errors)
		{
			renamed.Add(new ValidationResult(error.ErrorMessage, [.. error.MemberNames.Select(memberName)]));
		}

		return renamed;
	}

```

`System.Generators/ValidatorGenerator.Model.cs`: after the `PropertyModel` record (line 31) add

```csharp

	/// <summary>A property named otherwise in JSON (<c>[JsonPropertyName]</c>).</summary>
	/// <param name="Property">The property name.</param>
	/// <param name="JsonName">Its JSON name.</param>
	private sealed record JsonNameModel(string Property, string JsonName);
```

and in `ValidatedTypeModel` (lines 33-50) add the doc line `/// <param name="JsonNames">The properties named otherwise in JSON: their members are renamed to <c>$.json_name</c>.</param>` and the last parameter `EquatableArray<JsonNameModel> JsonNames`.

`System.Generators/ValidatorGenerator.Parser.cs`: after the constant added by B.8 add

```csharp
		private const string JsonPropertyNameAttributeName = "System.Text.Json.Serialization.JsonPropertyNameAttribute";
```

In `Validated` (lines 257-336): declare `List<JsonNameModel> jsonNames = [];` after `HashSet<string> seen = …;` (line 267); after `List<AttributeData> attributes = PropertyAttributes(property);` (line 283) add

```csharp
					if (JsonName(attributes) is { } jsonName)
					{
						jsonNames.Add(new JsonNameModel(property.Name, jsonName));
					}
```

and pass `jsonNames.ToEquatableArray()` as the last argument of `new ValidatedTypeModel(…)` (line 327-335). Add the helper after `PropertyAttributes`:

```csharp
		/// <summary>The JSON name of a property's <c>[JsonPropertyName]</c>, if it has one.</summary>
		private static string? JsonName(List<AttributeData> attributes) =>
			attributes.FirstOrDefault(static attribute => attribute.AttributeClass?.ToDisplayString() == JsonPropertyNameAttributeName)
				is { ConstructorArguments: [{ Value: string name }] } && name.Length > 0
				? name
				: null;
```

`System.Generators/ValidatorGenerator.Emitter.cs`, in `Write`:
- after the `s_display_type` lines (after line 171) add:

```csharp
			bool renames = type.JsonNames.Length > 0;
			if (renames)
			{
				source.AppendLine();
				source.AppendLine("\t// The JSON path of each member named otherwise in JSON: no naming policy converts it again.");
				source.AppendLine("\tprivate static string MemberName(string member) => member switch");
				source.AppendLine("\t{");
				foreach (JsonNameModel jsonName in type.JsonNames)
				{
					source.AppendLine($"\t\t{SymbolDisplay.FormatLiteral(jsonName.Property, quote: true)} => {SymbolDisplay.FormatLiteral("$." + jsonName.JsonName, quote: true)},");
				}

				source.AppendLine("\t\t_ => member,");
				source.AppendLine("\t};");
			}
```

- the two `ReturnIfErrors(source);` calls (lines 198, 204) become `ReturnIfErrors(source, renames);` and line 209 becomes `source.AppendLine($"\t\treturn {Returned(renames)};");`;
- replace `ReturnIfErrors` (lines 215-223) with:

```csharp
		private static void ReturnIfErrors(StringBuilder source, bool renames)
		{
			source.AppendLine();
			source.AppendLine("\t\tif (errors is not null)");
			source.AppendLine("\t\t{");
			source.AppendLine($"\t\t\treturn {Returned(renames)};");
			source.AppendLine("\t\t}");
			source.AppendLine();
		}

		// The errors, renamed when the type has members named otherwise in JSON.
		private static string Returned(bool renames) =>
			renames ? $"{Helper}.Rename(errors, MemberName)" : $"({Results})errors ?? global::System.Array.Empty<{DataAnnotations}.ValidationResult>()";
```

(`(Results)errors` in the early return becomes `(Results)errors ?? Array.Empty<…>()`, equivalent there since `errors` is not null.)

`AspNetCore.Net/Http/HttpResultContext.cs`: add `using System.ComponentModel.DataAnnotations;` and `using System.Text.Json;` to the usings and `using Microsoft.Extensions.Options;` after `using Microsoft.Extensions.Hosting;`. In `ToResult`'s switch add, after the `ResultException` arm:

```csharp
			ValidationException validation => validation
				.ToResult(NamingPolicy(context))
				.WithDetail(StatusCodeExtension(context).GetDetail(HttpStatusCode.BadRequest)),
```

and add the members:

```csharp
	/// <summary>The policy of the validation error keys: the <see cref="JsonSerializerOptions.PropertyNamingPolicy"/> of the
	/// registered <see cref="Microsoft.AspNetCore.Http.Json.JsonOptions"/> (camelCase, the web default), the names as
	/// declared when the application set it to <see langword="null"/>; <see langword="null"/> (camelCase) without
	/// options.</summary>
	internal static JsonNamingPolicy? NamingPolicy(HttpContext context) =>
		context.RequestServices.GetService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>() is { } options
			? options.Value.SerializerOptions.PropertyNamingPolicy ?? DeclaredNamePolicy.Instance
			: null;

	/// <summary>The names as declared: the JSON options' <see langword="null"/> policy.</summary>
	private sealed class DeclaredNamePolicy : JsonNamingPolicy
	{
		internal static readonly DeclaredNamePolicy Instance = new();

		public override string ConvertName(string name) => name;
	}
```

`AspNetCore.Net/Http/ResultEndpointValidator.cs`: add `using System.Text.Json;` (after `using System.Results;`); in `ValidateCoreAsync` (line 65) add `JsonNamingPolicy? namingPolicy = HttpResultContext.NamingPolicy(context.HttpContext);` after `IList<object?> values = context.Arguments;` and pass it as the third argument of both `ApplyValidationAsync` calls (lines 81, 89); `ApplyValidationAsync` (line 112) gains the parameter `JsonNamingPolicy? namingPolicy` after `Result? failure`, and its lines 125 and 129 become `Combine(failure, validationResults.ToResult(namingPolicy))` and `Combine(failure, validationException.ToResult(namingPolicy))`.

Tests whose keys were CLR names: `AspNetCore.Net.Tests/AspNetCoreCorrectnessTests.cs:403` `"\"Name\":[\"Name is required.\"]"` → `"\"name\":[\"Name is required.\"]"`; `AspNetCore.Net.Tests/EndpointValidatorPassTests.cs:87` `Assert.Equal(["Id", "Name"], …)` → `Assert.Equal(["id", "name"], …)`; `Samples/Social.Api.Tests/AccountTests.cs:56` `TryGetProperty("BirthDate", out _)` → `TryGetProperty("birthDate", out _)` (the Samples consume the packages: this expectation is verified by section I on 10.1.3).

- [ ] **Step 4: Run to green**

`LIBS="System.Net/System.Net.csproj System.Validations/System.Validations.csproj System.Generators/System.Generators.csproj AspNetCore.Net/AspNetCore.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj System.Validations.Tests/System.Validations.Tests.csproj System.Generators.Tests/System.Generators.Tests.csproj AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj System.Handlers.Tests/System.Handlers.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → all pass except `PublicApi_MatchesTheApprovedSnapshot` (Validations), whose received file adds exactly `public static System.Collections.Generic.IReadOnlyCollection<System.ComponentModel.DataAnnotations.ValidationResult> Rename(System.Collections.Generic.ICollection<System.ComponentModel.DataAnnotations.ValidationResult>? errors, System.Func<string, string> memberName) { }` in `GeneratedValidation`; copy it over the approved file (as in B.8 Step 4) and run again → PASS, 0 warnings.

- [ ] **Step 5: Docs**

- `System.Validations/README.md`, new subsection before "### Messages" (line 159):

````markdown
### Error keys

The keys of validation errors are the JSON names the client sent. The generated attribute validator names a property
with `[JsonPropertyName]` by its JSON path (`$.order_reference`), which is kept as written; any other member name goes
through the naming policy of the application's JSON options (camelCase by default: `CustomerName` → `customerName`,
`Lines[0].Quantity` → `lines[0].quantity`). A hand-written validator names a `[JsonPropertyName]` member the same way:

```csharp
[new ValidationResult("The reference is taken.", ["$.order_reference"])]
```
````

- `System.Net/README.md`, under "### Validation exceptions": add "`ToResult()` of validation results or of a `ValidationException` keys the errors by JSON name: a member path goes through the `JsonNamingPolicy` passed (`null`: camelCase), a JSON path (`$.name`) is kept as written after `$.`."
- `AspNetCore.Net/README.md`, in the endpoint validation section (line 266) add: "Error keys follow the `PropertyNamingPolicy` of the registered `JsonOptions` (camelCase by default; a `null` policy keeps the declared names), as do those of a `ValidationException` answered by the middleware."

- [ ] **Step 6: Commit**

```bash
git add System.Net System.Net.Tests System.Validations System.Validations.Tests System.Generators System.Generators.Tests AspNetCore.Net AspNetCore.Net.Tests Samples/Social.Api.Tests/AccountTests.cs
git commit -m "Validation error keys are JSON names: [JsonPropertyName] through the generated validator, else the registered naming policy"
```

---

### Task B.10: MVC gates binder messages and writes the result's status (B7)

**Files:**
- Modify: `AspNetCore.Mvc/MvcResultExtensions.cs:34-76`
- Modify: `AspNetCore.Mvc/ControllerResultMvcOptions.cs:52`
- Modify: `AspNetCore.Mvc/Filters/ControllerResultValidationFilterAttribute.cs:40`
- Modify: `AspNetCore.Mvc/Filters/ControllerResultFilter.cs:27-81`
- Modify tests: `AspNetCore.Mvc.Tests/ModelStatePassTests.cs:25`, `AspNetCore.Mvc.Tests/MvcResultExtensionsTests.cs:251`
- Create: `AspNetCore.Mvc.Tests/MvcHardeningTests.cs`
- Snapshot: `AspNetCore.Mvc.Tests/PublicApi/Xpandables.AspNetCore.Mvc.approved.txt`
- Modify docs: `AspNetCore.Mvc/README.md:58-67,108-117`

**Interfaces:**
- Consumes: `ResultHeaderWriter.CarriesBody` (B.3), `HttpResultContext.ClientClosedRequest` (B.4), `HttpResultContext.AsServerFailure` (B.5), `ResultLog.Failure(ILogger, HttpContext, Result, Exception?)` (B.7), `HttpResultContext.IsDevelopment`, `HttpResultContext.StatusCodeExtension`.
- Produces: `public static Result ToResult(this ModelStateDictionary modelState, HttpStatusCode statusCode = HttpStatusCode.BadRequest, bool isDevelopment = false)` — outside development, an error under a JSON-path key (`$`, `$.items[0].id`: an input formatter's) gets the status detail as message.
- Produces: `internal static BadRequestObjectResult ToBadRequestResult(this ModelStateDictionary modelState, HttpContext context)` — environment and status texts of the request.
- Produces: `ControllerResultFilter` — the result's status wins over the `ObjectResult`'s; a failure (4xx/5xx) is problem details; a body only for a 2xx other than 204; a 499 on a live request is a 500.

- [ ] **Step 1: Write the failing tests** — `AspNetCore.Mvc.Tests/MvcHardeningTests.cs` (license header, then):

```csharp
using System.Net;
using System.Results;
using System.Text;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace AspNetCore.Mvc.Tests;

/// <summary>Section B of 10.1.3 on the MVC path.</summary>
public sealed class MvcHardeningTests
{
	[Theory] // defect: the JSON parser's message (CLR types, positions) went to every client
	[InlineData("Production", false)]
	[InlineData("Development", true)]
	public async Task ApiController_JsonError_EchoesTheParserMessageOnlyInDevelopment(string environment, bool echoed)
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = environment });
		builder.WebHost.UseUrls("http://127.0.0.1:0");
		builder.Logging.ClearProviders();
		builder.Services.AddControllers().AddApplicationPart(typeof(MvcHardeningTests).Assembly);
		builder.Services.AddXControllerResultMvcOptions();
		await using WebApplication app = builder.Build();
		app.MapControllers();
		await app.StartAsync();

		using HttpClient http = new() { BaseAddress = new Uri(app.Urls.First()) };
		using StringContent content = new("""{"quantity":"many"}""", Encoding.UTF8, "application/json");
		using HttpResponseMessage response = await http.PostAsync(new Uri("/gated-orders", UriKind.Relative), content);
		string body = await response.Content.ReadAsStringAsync();
		await app.StopAsync();

		Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
		Assert.Contains("$.quantity", body, StringComparison.Ordinal);
		Assert.Equal(echoed, body.Contains("System.Int32", StringComparison.Ordinal));
	}

	[Fact] // defect: Ok(result) kept 200 over the result's 201
	public async Task Filter_TheResultsStatus_WinsOverTheActionResults()
	{
		ResultExecutingContext executing = Executing(new OkObjectResult(Result.Created("order")));

		await new ControllerResultFilter().OnResultExecutionAsync(executing, () => Task.FromResult<ResultExecutedContext>(null!));

		ObjectResult objectResult = Assert.IsAssignableFrom<ObjectResult>(executing.Result);
		Assert.Equal(StatusCodes.Status201Created, objectResult.StatusCode);
		Assert.Equal("order", objectResult.Value);
	}

	[Fact] // B3: a redirect is its status and Location, never problem details
	public async Task Filter_Redirect_IsAStatusCodeResult()
	{
		ResultExecutingContext executing = Executing(new ObjectResult(Result.Success(HttpStatusCode.Found).WithLocation(new Uri("/orders/42", UriKind.Relative))));

		await new ControllerResultFilter().OnResultExecutionAsync(executing, () => Task.FromResult<ResultExecutedContext>(null!));

		Assert.Equal(StatusCodes.Status302Found, Assert.IsType<StatusCodeResult>(executing.Result).StatusCode);
		Assert.Equal("/orders/42", executing.HttpContext.Response.Headers.Location);
	}

	[Fact] // B8: a 204 never carries a body
	public async Task Filter_NoContentWithAValue_IsAStatusCodeResult()
	{
		ResultExecutingContext executing = Executing(new ObjectResult(Result.Success("ignored", HttpStatusCode.NoContent)));

		await new ControllerResultFilter().OnResultExecutionAsync(executing, () => Task.FromResult<ResultExecutedContext>(null!));

		Assert.Equal(StatusCodes.Status204NoContent, Assert.IsType<StatusCodeResult>(executing.Result).StatusCode);
	}

	[Fact] // B5: a 499 on a live request is a server failure
	public async Task Filter_ClientClosedRequestOnALiveRequest_IsA500()
	{
		ResultExecutingContext executing = Executing(new ObjectResult(new OperationCanceledException().ToResult()));

		await new ControllerResultFilter().OnResultExecutionAsync(executing, () => Task.FromResult<ResultExecutedContext>(null!));

		Assert.Equal(StatusCodes.Status500InternalServerError, Assert.IsAssignableFrom<ObjectResult>(executing.Result).StatusCode);
	}

	private static ResultExecutingContext Executing(IActionResult actionResult)
	{
		ServiceCollection services = new();
		services.AddLogging();
		services.AddProblemDetails();
		services.AddSingleton<IWebHostEnvironment>(new TestEnvironment());
		DefaultHttpContext context = new() { RequestServices = services.BuildServiceProvider() };
		context.Response.Body = new MemoryStream();
		return new(new ActionContext(context, new RouteData(), new ActionDescriptor()), [], actionResult, controller: new object());
	}

	private sealed class TestEnvironment : IWebHostEnvironment
	{
		public string WebRootPath { get; set; } = string.Empty;
		public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
		public string ApplicationName { get; set; } = "Tests";
		public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
		public string ContentRootPath { get; set; } = string.Empty;
		public string EnvironmentName { get; set; } = "Production";
	}
}

[ApiController]
[Route("gated-orders")]
public sealed class GatedOrdersController : ControllerBase
{
	[HttpPost]
	public IActionResult Create(GatedOrder order) => Ok(order);
}

public sealed record GatedOrder
{
	public int Quantity { get; init; }
}
```

- [ ] **Step 2: Run, expect failure** — `LIBS="AspNetCore.Mvc/AspNetCore.Mvc.csproj" TESTS="AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~MvcHardeningTests"` → FAIL: Production body contains `System.Int32`; status 200 kept for `Ok(Result.Created(…))`; the redirect is problem details; the 204 is an `ObjectResult`; the 499 is written as 499.

- [ ] **Step 3: Implement**

`AspNetCore.Mvc/MvcResultExtensions.cs`, replace lines 34-76 with:

```csharp
	/// <summary>
	/// Converts the specified model state to a failed result carrying its errors.
	/// </summary>
	/// <remarks>Each key with errors becomes one entry, in the model state's order. MVC's model level (the empty key) and
	/// System.Text.Json's root (<c>$</c>) share <see cref="ValidationResultExtensions.ObjectLevelKey"/>; a JSON path
	/// (<c>$.items[0].id</c>) stays as it is. An error without a message — a binding exception — or with a blank one gets
	/// MVC's own text, never the exception's message. Outside development, the message of an error an input formatter
	/// added (under a JSON-path key: the parser's text, with CLR types and positions) is the status detail, as the minimal
	/// API path answers a binding failure.</remarks>
	/// <param name="modelState">The model state. Cannot be null.</param>
	/// <param name="statusCode">The status of the result. The default is 400.</param>
	/// <param name="isDevelopment">Whether the input formatters' messages are kept (development).</param>
	/// <returns>A failed result with the model state's errors.</returns>
	public static Result ToResult(
		this ModelStateDictionary modelState,
		HttpStatusCode statusCode = HttpStatusCode.BadRequest,
		bool isDevelopment = false)
	{
		ArgumentNullException.ThrowIfNull(modelState);
		return ToResult(modelState, statusCode, isDevelopment ? null : statusCode.Detail);
	}

	/// <summary>The answer to an invalid model: a 400 carrying the model state as a failed result, which
	/// <see cref="Mvc.Filters.ControllerResultFilter"/> writes as problem details; the formatters' messages gated by the
	/// environment of the request, with its registered status texts.</summary>
	internal static BadRequestObjectResult ToBadRequestResult(this ModelStateDictionary modelState, HttpContext context) =>
		new(ToResult(
			modelState,
			HttpStatusCode.BadRequest,
			HttpResultContext.IsDevelopment(context) ? null : HttpResultContext.StatusCodeExtension(context).GetDetail(HttpStatusCode.BadRequest)));

	/// <summary>The failure of <paramref name="modelState"/>; the message of an error under a JSON-path key is
	/// <paramref name="formatterMessage"/> unless it is <see langword="null"/> (development).</summary>
	private static Result ToResult(ModelStateDictionary modelState, HttpStatusCode statusCode, string? formatterMessage)
	{
		Result result = Result.Failure(statusCode);
		foreach (KeyValuePair<string, ModelStateEntry> pair in modelState)
		{
			ModelErrorCollection errors = pair.Value.Errors;
			if (errors.Count == 0)
			{
				continue;
			}

			// An input formatter keys its errors by JSON path ($, $.items[0].id): their messages are the parser's.
			bool fromFormatter = formatterMessage is not null && pair.Key.StartsWith('$');
			string[] messages = new string[errors.Count];
			for (int index = 0; index < messages.Length; index++)
			{
				// A blank message would be dropped from the problem details, the error with it.
				string message = errors[index].ErrorMessage;
				messages[index] = fromFormatter
					? formatterMessage!
					: string.IsNullOrWhiteSpace(message) ? DefaultErrorMessage : message;
			}

			// The model level and the JSON root share a key: the collection merges their messages.
			result.Errors.Add(new ElementEntry(pair.Key.Length == 0 ? ValidationResultExtensions.ObjectLevelKey : pair.Key, messages));
		}

		return result;
	}
```

`AspNetCore.Mvc/ControllerResultMvcOptions.cs:52` → `options.InvalidModelStateResponseFactory = static context => context.ModelState.ToBadRequestResult(context.HttpContext);`; `AspNetCore.Mvc/Filters/ControllerResultValidationFilterAttribute.cs:40` → `context.Result = context.ModelState.ToBadRequestResult(context.HttpContext);`.

`AspNetCore.Mvc/Filters/ControllerResultFilter.cs`: add `using System.Net;` (before `using System.Results;`). Class remarks lines 31-36 get, after the first sentence: "The result's status wins over the action result's own (`Ok(Result.Created(order))` answers 201)." Replace lines 39-81 (`OnResultExecutionAsync` with its docs) with:

```csharp
	/// <inheritdoc/>
	/// <remarks>A failure (4xx, 5xx) becomes problem details with its status, as on the minimal API path; a success with a
	/// value and a status that carries a body (a 2xx other than 204) is written as that value, with the result's status;
	/// any other result becomes an empty response with its status (a redirect with its <c>Location</c>). A 499 on a request
	/// that was not aborted is a 500. The <see cref="Result"/> envelope itself is never serialized.</remarks>
	public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(next);

		if (context.Result is ObjectResult { Value: Result returned } objectResult)
		{
			HttpContext httpContext = context.HttpContext;

			// A 499 the request did not cause is a server failure, as on the minimal API path.
			Result result = returned.StatusCode == HttpResultContext.ClientClosedRequest && !httpContext.RequestAborted.IsCancellationRequested
				? HttpResultContext.AsServerFailure(returned, httpContext)
				: returned;

			await ResultFailureWriter
				.HeaderWriter(httpContext)
				.WriteAsync(httpContext, result)
				.ConfigureAwait(false);

			int statusCode = (int)result.StatusCode;

			if (result.IsFailure)
			{
				if (httpContext.RequestServices.GetService<ILoggerFactory>() is { } loggerFactory)
				{
					ResultLog.Failure(loggerFactory.CreateLogger(ResultLog.CategoryName), httpContext, result, result.Exception);
				}

				context.Result = new ObjectResult(ToProblemDetails(httpContext, result))
				{
					StatusCode = statusCode
				};
			}
			else if (ResultHeaderWriter.CarriesBody(result) && result.GetObjectValue() is { } value)
			{
				// The result's status, not the action result's own: Ok(Result.Created(order)) answers 201.
				objectResult.Value = value;
				objectResult.StatusCode = statusCode;
			}
			else
			{
				// No body: a success without a value, a 204, a redirect (its Location written above) or a 304.
				context.Result = new StatusCodeResult(statusCode);
			}
		}

		await next().ConfigureAwait(false);
	}
```

Tests whose JSON-root message is the subject (development keeps it): `AspNetCore.Mvc.Tests/ModelStatePassTests.cs:25` `modelState.ToResult(HttpStatusCode.UnprocessableEntity)` → `modelState.ToResult(HttpStatusCode.UnprocessableEntity, isDevelopment: true)`; `AspNetCore.Mvc.Tests/MvcResultExtensionsTests.cs:251` (`ToResult_RootAndModelLevelErrors_ShareTheObjectLevelKey`) `modelState.ToResult()` → `modelState.ToResult(isDevelopment: true)`. Add to `MvcResultExtensionsTests`:

```csharp
	[Fact] // B7: outside development an input formatter's message is the status detail
	public void ToResult_FormatterError_IsGatedOutsideDevelopment()
	{
		ModelStateDictionary modelState = new();
		modelState.AddModelError("$.quantity", "The JSON value could not be converted to System.Int32.");
		modelState.AddModelError("Name", "The Name field is required.");

		Result production = modelState.ToResult();
		Result development = modelState.ToResult(isDevelopment: true);

		Assert.Equal(HttpStatusCode.BadRequest.Detail, production.Errors["$.quantity"]!.Values.ToString());
		Assert.Equal("The Name field is required.", production.Errors["Name"]!.Values.ToString());
		Assert.Equal("The JSON value could not be converted to System.Int32.", development.Errors["$.quantity"]!.Values.ToString());
	}
```

- [ ] **Step 4: Run to green** — `LIBS="AspNetCore.Mvc/AspNetCore.Mvc.csproj" TESTS="AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → all pass except `PublicApi_MatchesTheApprovedSnapshot`, whose received file changes exactly the `MvcResultExtensions.ToResult` line (it gains `bool isDevelopment = false`); copy `AspNetCore.Mvc.Tests/PublicApi/Xpandables.AspNetCore.Mvc.received.txt` over `Xpandables.AspNetCore.Mvc.approved.txt`, delete the received file, run again → PASS, 0 warnings.

- [ ] **Step 5: Docs** — `AspNetCore.Mvc/README.md`:
- lines 58-67 (the four numbered rules) become: "1. the registered `IResultHeaderWriter` … writes the status, the content type of a response with a body (when none is set), the `Location` of a 201 or a redirect and the result's headers — nothing is written once the response has started; 2. a **failure** (4xx, 5xx) becomes an `ObjectResult` with the problem details and the result's status; a 499 on a request that was not aborted is a 500; 3. a **success with a value**, whose status carries a body (a 2xx other than 204), writes that value with the **result's status** (`Ok(Result.Created(order))` answers 201); 4. **any other result** — a success without a value, a 204, a redirect, a 304 — becomes a `StatusCodeResult` with the result's status (no body)."
- line 108 `Result failure = ModelState.ToResult();                              // 400` stays; add after line 111: `Result withParserMessages = ModelState.ToResult(isDevelopment: true); // keeps the input formatters' messages`.
- lines 114-117 (the `ModelState.ToResult` bullet) end with: "Outside development (`isDevelopment: false`, the default; `[ApiController]`'s factory and `[ControllerResultValidationFilter]` read the request's environment), an error under a JSON-path key — an input formatter's, whose message is the parser's (CLR types, positions) — gets the status detail as message, as the minimal API path answers a binding failure."

- [ ] **Step 6: Commit**

```bash
git add AspNetCore.Mvc AspNetCore.Mvc.Tests
git commit -m "AspNetCore.Mvc: input formatter messages gated by environment; the result's status wins; redirects, 204 and 499 as on the minimal API path"
```

---

### Task B.11: MemoryAwareCache sweeps by default, expires on read, builds once per key (B10)

**Files:**
- Modify: `System.Net/MemoryAwareCache.cs:23-95` (docs, constructors), `:97-171` (`GetOrAdd`, `TryGetValue`), new private `TryGetLive`
- Modify: `System.Net/WeakCacheEntry.cs:32-74` (constructor and `IsExpired` take the caller's clock)
- Modify tests: `System.Net.Tests/MemoryAwareCacheTests.cs:118-130` (comment), new tests; `System.Net.Tests/WeakCacheEntryTests.cs`
- Modify docs: `System.Net/README.md:754-783`

**Interfaces:**
- Produces: `public MemoryAwareCache(TimeProvider? timeProvider = null)` — sweeps dead entries every 5 minutes, no age limit; `public MemoryAwareCache(TimeSpan cleanupInterval, TimeSpan maxAge)` and `public MemoryAwareCache(TimeSpan cleanupInterval, TimeSpan maxAge, TimeProvider timeProvider)` — `cleanupInterval <= TimeSpan.Zero` disables the sweep; `maxAge` applies on every read either way.
- Produces: `TryGetValue` / `GetOrAdd` treat an entry older than `maxAge` as missing; `GetOrAdd` runs the factory once per key under concurrent misses.
- Produces: `public WeakCacheEntry(T value, DateTime createdAtUtc)`, `public bool IsExpired(TimeSpan maxAge, DateTime utcNow)`; `WeakCacheEntry(T)` and `IsExpired(TimeSpan)` (which read `DateTime.UtcNow`) are removed.

- [ ] **Step 1: Write the failing tests** — append to `MemoryAwareCacheTests` (before `// Reference-identity key …`, line 260):

```csharp
	[Fact] // defect: the parameterless cache never swept
	public void DefaultCache_SweepsEveryFiveMinutes()
	{
		var time = new ManualTimeProvider();
		using var cache = new MemoryAwareCache<string, object>(time);

		ManualTimer timer = Assert.Single(time.Timers);
		Assert.Equal(TimeSpan.FromMinutes(5), timer.Period);
	}

	[Fact] // defect: a read returned an expired entry until the next sweep
	public void Read_ExpiredEntry_IsAMiss()
	{
		var time = new ManualTimeProvider();
		using var cache = new MemoryAwareCache<string, object>(TimeSpan.Zero, TimeSpan.FromMinutes(1), time);
		object stale = new();
		_ = cache.AddOrUpdate("key", stale);

		time.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromTicks(1));

		Assert.False(cache.TryGetValue("key", out _));
		Assert.NotSame(stale, cache.GetOrAdd("key", static _ => new object()));
		GC.KeepAlive(stale);
	}

	[Fact] // defect: concurrent misses each ran the factory
	public void GetOrAdd_ConcurrentMisses_RunTheFactoryOnce()
	{
		using var cache = new MemoryAwareCache<string, object>();
		int runs = 0;
		int participants = Math.Clamp(Environment.ProcessorCount, 2, 8);
		object[] seen = new object[participants];
		using var barrier = new Barrier(participants);

		Thread[] threads = [.. Enumerable.Range(0, participants).Select(index => new Thread(() =>
		{
			barrier.SignalAndWait();
			seen[index] = cache.GetOrAdd("key", _ =>
			{
				_ = Interlocked.Increment(ref runs);
				Thread.Sleep(50);
				return new object();
			});
		}))];
		Array.ForEach(threads, static thread => thread.Start());
		Array.ForEach(threads, static thread => thread.Join());

		Assert.Equal(1, runs);
		Assert.All(seen, value => Assert.Same(seen[0], value));
	}
```

`System.Net.Tests/WeakCacheEntryTests.cs`: insert `	private static readonly DateTime Created = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);` and a blank line after the opening brace of the class (line 4), then:

```bash
perl -pi -e 's/new WeakCacheEntry<object>\((obj|new object\(\))\)/new WeakCacheEntry<object>($1, Created)/g; s/=> new\(new object\(\)\);/=> new(new object(), Created);/; s/\.IsExpired\((TimeSpan\.[A-Za-z]+(?:\([^)]*\))?)\)/.IsExpired($1, Created)/g' System.Net.Tests/WeakCacheEntryTests.cs
```

and replace the test `CreatedAt_ReturnsCreationTime` (its `DateTime.UtcNow` window) with:

```csharp
	[Fact]
	public void CreatedAt_IsTheGivenTime() => Assert.Equal(Created, new WeakCacheEntry<object>(new object(), Created).CreatedAt);

	[Fact] // the age is measured against the time the caller passes: the cache's clock
	public void IsExpired_PastMaxAge_ReturnsTrue()
	{
		var entry = new WeakCacheEntry<object>(new object(), Created);

		Assert.False(entry.IsExpired(TimeSpan.FromMinutes(5), Created.AddMinutes(5)));
		Assert.True(entry.IsExpired(TimeSpan.FromMinutes(5), Created.AddMinutes(5).AddTicks(1)));
	}
```

- [ ] **Step 2: Run, expect failure** — `LIBS="System.Net/System.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~MemoryAwareCacheTests|FullyQualifiedName~WeakCacheEntryTests"` → FAIL: `error CS1503` (`MemoryAwareCache(TimeProvider)` and `WeakCacheEntry(object, DateTime)` do not exist).

- [ ] **Step 3: Implement**

`System.Net/WeakCacheEntry.cs`, replace lines 32-74 (both constructors, `TryGetValue` kept as is, both `IsExpired`) with:

```csharp
	/// <summary>
	/// Initializes a new entry that weakly references <paramref name="value"/>, created at <paramref name="createdAtUtc"/>.
	/// </summary>
	/// <param name="value">The value to reference.</param>
	/// <param name="createdAtUtc">The creation time (UTC) the entry's age is measured from: the clock of the cache that holds
	/// it (<see cref="TimeProvider.GetUtcNow"/>).</param>
	public WeakCacheEntry(T value, DateTime createdAtUtc)
	{
		_weakReference = new WeakReference<T>(value);
		_createdAt = createdAtUtc;
	}

	/// <summary>
	/// Attempts to retrieve the target object referenced by the current instance.
	/// </summary>
	/// <param name="value">When this method returns, contains the target object if it is available; otherwise, <see
	/// langword="null"/>.</param>
	/// <returns><see langword="true"/> if the target object is available and successfully retrieved; otherwise, <see
	/// langword="false"/>.</returns>
	public readonly bool TryGetValue(out T? value) => _weakReference.TryGetTarget(out value);

	/// <summary>
	/// Determines whether the entry is expired at <paramref name="utcNow"/>: older than <paramref name="maxAge"/>. If
	/// <paramref name="maxAge"/> is less than or equal to <see cref="TimeSpan.Zero"/>, the entry never expires.
	/// </summary>
	/// <remarks>Expiration is absolute: it is measured from the moment the entry was created, not from the last read.</remarks>
	/// <param name="maxAge">The maximum age of the entry.</param>
	/// <param name="utcNow">The current time (UTC), from the clock the entry was created with.</param>
	/// <returns><see langword="true"/> if the entry is older than <paramref name="maxAge"/>; otherwise,
	/// <see langword="false"/>.</returns>
	public readonly bool IsExpired(TimeSpan maxAge, DateTime utcNow) =>
		maxAge > TimeSpan.Zero && utcNow - _createdAt > maxAge;
```

`System.Net/MemoryAwareCache.cs`:
- class remarks (lines 27-30): "…Items are periodically cleaned up according to the specified cleanup interval and maximum age…" → "The parameterless constructor sweeps collected entries every 5 minutes. A read never returns an entry older than the maximum age (measured from insertion, not from the last read), and the sweep removes such entries and collected ones. `GetOrAdd` runs the factory once per key under concurrent misses. The cache is safe for concurrent access from multiple threads. After disposal, the cache should not be used."
- add after line 37: `	// One gate per key being built: concurrent misses of a key wait for the first factory run.` / `	private readonly ConcurrentDictionary<TKey, Lock> _gates = new();` and `	private static readonly TimeSpan s_defaultCleanupInterval = TimeSpan.FromMinutes(5);`.
- replace lines 45-60 (the first constructor and its docs) with:

```csharp
	/// <summary>
	/// Initializes a cache that sweeps collected entries every 5 minutes; its entries do not expire by age.
	/// </summary>
	/// <param name="timeProvider">The time provider of the sweep timer and of the entries' ages;
	/// <see cref="TimeProvider.System"/> when <see langword="null"/>.</param>
	public MemoryAwareCache(TimeProvider? timeProvider = null)
		: this(s_defaultCleanupInterval, TimeSpan.Zero, timeProvider ?? TimeProvider.System)
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="MemoryAwareCache{TKey, TValue}"/> class with the specified cleanup
	/// interval and maximum item age, on the system clock.
	/// </summary>
	/// <param name="cleanupInterval">The interval of the sweep; <see cref="TimeSpan.Zero"/> or less disables it.</param>
	/// <param name="maxAge">The maximum age of an entry, checked on every read and by the sweep; <see cref="TimeSpan.Zero"/>
	/// or less: no age limit.</param>
	public MemoryAwareCache(TimeSpan cleanupInterval, TimeSpan maxAge)
		: this(cleanupInterval, maxAge, TimeProvider.System)
	{
	}
```

- in the remarks of the third constructor (lines 66-69) replace "Set <paramref name="cleanupInterval"/> to <see cref="TimeSpan.Zero"/> to disable automatic cleanup; in this case <paramref name="maxAge"/> is ignored and items are never removed from the cache." with "Set <paramref name="cleanupInterval"/> to <see cref="TimeSpan.Zero"/> to disable the sweep: <paramref name="maxAge"/> still applies on every read."
- replace `GetOrAdd` (lines 97-134) with:

```csharp
	/// <summary>
	/// Retrieves the value associated with the specified key from the cache, or adds a new value if the key does not
	/// exist, its value was collected or it is older than the maximum age.
	/// </summary>
	/// <remarks>Concurrent misses of the same key run <paramref name="factory"/> once: the others wait for it and return
	/// its value. The factory runs under the key's lock: it must not wait on another thread's call for the same key.</remarks>
	/// <param name="key">The key of the value to retrieve or add.</param>
	/// <param name="factory">A function that generates a new value to add to the cache if the key does not exist. The function takes the key
	/// as a parameter and returns the value to be added.</param>
	/// <returns>The value associated with the specified key.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="factory"/> is <see langword="null"/>.</exception>
	/// <exception cref="ObjectDisposedException">The cache has been disposed.</exception>
	public TValue GetOrAdd(TKey key, Func<TKey, TValue> factory)
	{
		ArgumentNullException.ThrowIfNull(factory);
		ObjectDisposedException.ThrowIf(IsDisposed, this);

		if (TryGetLive(key, out TValue? value))
		{
			return value;
		}

		// One factory run per key: a concurrent miss of the same key waits for it, then reads its value.
		Lock gate = _gates.GetOrAdd(key, static _ => new Lock());
		try
		{
			lock (gate)
			{
				if (TryGetLive(key, out value))
				{
					return value;
				}

				value = factory(key);

				// An unconditional write, not TryAdd: a collected or expired entry still occupies the key.
				_cache[key] = CreateEntry(value);
				return value;
			}
		}
		finally
		{
			_ = _gates.TryRemove(new KeyValuePair<TKey, Lock>(key, gate));
		}
	}
```

- replace `TryGetValue` (lines 158-171) with:

```csharp
	/// <summary>
	/// Attempts to retrieve the value associated with the specified key from the cache.
	/// </summary>
	/// <param name="key">The key whose associated value is to be retrieved.</param>
	/// <param name="value">When this method returns, contains the value associated with the specified key, if it is found,
	/// alive and not older than the maximum age, and the cache is not disposed; otherwise, <see langword="null"/>.</param>
	/// <returns><see langword="true"/> if a live, unexpired value is found and the cache is not disposed; otherwise,
	/// <see langword="false"/>.</returns>
	public bool TryGetValue(TKey key, out TValue? value)
	{
		value = null;
		return !IsDisposed && TryGetLive(key, out value);
	}

	/// <summary>The live value of <paramref name="key"/>, unless its entry is older than the maximum age.</summary>
	private bool TryGetLive(TKey key, [NotNullWhen(true)] out TValue? value)
	{
		if (_cache.TryGetValue(key, out WeakCacheEntry<TValue> entry)
			&& !entry.IsExpired(_maxAge, _timeProvider.GetUtcNow().UtcDateTime)
			&& entry.TryGetValue(out value))
		{
			return true;
		}

		value = null;
		return false;
	}
```

and add `using System.Diagnostics.CodeAnalysis;` after `using System.Collections.Concurrent;`.

In `System.Net.Tests/MemoryAwareCacheTests.cs:121` the comment `// Documented contract: a zero interval disables automatic cleanup and maxAge is ignored.` → `// A zero interval disables the sweep; a zero maxAge sets no age limit on reads.`

- [ ] **Step 4: Run to green** — `LIBS="System.Net/System.Net.csproj System.Net.Benchmarks/System.Net.Benchmarks.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings (the benchmark's `new MemoryAwareCache<string, User>()` still compiles).

- [ ] **Step 5: Docs** — `System.Net/README.md:756-762` (the paragraph under "### Weak-reference cache") becomes: "`MemoryAwareCache<TKey, TValue>` holds its values through `WeakReference<T>` (`WeakCacheEntry<T>`), so a value no other code references can be garbage collected. The parameterless cache sweeps collected entries every 5 minutes. With `cleanupInterval` and `maxAge`, the sweep runs every `cleanupInterval` (`TimeSpan.Zero` or less: no sweep) and removes collected entries and entries older than `maxAge`; a read never returns an entry older than `maxAge` (measured from insertion), sweep or not. Sweeps never overlap. The cache is safe for concurrent use; `GetOrAdd` runs the factory once per key under concurrent misses (the others wait for its value)." and the test example (lines 774-776) becomes `using var testCache = new MemoryAwareCache<string, Template>(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(30), fakeTimeProvider);` preceded by `// Tests: a TimeProvider drives the timer and the entry ages (new MemoryAwareCache<string, Template>(fakeTimeProvider) for the default sweep)`.

- [ ] **Step 6: Commit**

```bash
git add System.Net System.Net.Tests
git commit -m "System.Net: MemoryAwareCache sweeps every 5 minutes by default, never reads an expired entry, runs the factory once per key; WeakCacheEntry takes the cache's clock"
```

---

### Task B.12: Cryptography refuses weak input; the generator's alphabet is ASCII (B11)

**Files:**
- Modify: `System.Net/TextCryptography.cs:57-69` (docs, new constant), `:152-167` (`Decrypt` checks), `:190-208` (`HashPassword`)
- Modify: `System.Net/TextGenerator.cs:29-33`
- Modify tests: `System.Net.Tests/TextCryptographyTests.cs:141-156`, new tests; `System.Net.Tests/TextGeneratorTests.cs:86-104`
- Modify docs: `System.Net/README.md:804-817`

**Interfaces:**
- Produces: `public const int MinPasswordIterations = 100_000;`; `HashPassword(string password, int iterations = DefaultPasswordIterations)` throws `ArgumentNullException` for `null`, `ArgumentException` for `""`, `ArgumentOutOfRangeException` below 100 000 or above 10 000 000. `VerifyPassword` still reads any count from 1 to 10 000 000 from a stored hash.
- Produces: `Decrypt` throws `CryptographicException` for a payload shorter than version + nonce + tag, a wrong version or a salt that is not 16 bytes, before deriving the key. Format and version byte unchanged.
- Produces: `TextGenerator.LookupCharacters == "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_"`.

- [ ] **Step 1: Write the failing tests** — in `System.Net.Tests/TextCryptographyTests.cs`: in `HashPassword_WithAnIterationCount_StoresItAndVerifies` (lines 141-149) replace `1_000` with `100_000` and `"pbkdf2-sha256$1000$"` with `"pbkdf2-sha256$100000$"`; add `[InlineData(1)]` and `[InlineData(99_999)]` to `HashPassword_IterationCountOutOfRange_Throws` (line 151); add:

```csharp
	[Fact] // defect: an empty password was hashed
	public void HashPassword_EmptyPassword_Throws() =>
		Assert.Throws<ArgumentException>(() => TextCryptography.HashPassword(string.Empty));

	[Theory] // defect: a salt Encrypt cannot have written cost a 600 000-iteration derivation before failing
	[InlineData(0)]
	[InlineData(8)]
	[InlineData(32)]
	public void Decrypt_SaltOfAnotherLength_FailsBeforeTheKeyDerivation(int saltLength)
	{
		EncryptedValue encrypted = TextCryptography.Encrypt("data", Key);
		EncryptedValue altered = encrypted with { Salt = Convert.ToBase64String(new byte[saltLength]) };
		var watch = System.Diagnostics.Stopwatch.StartNew();

		for (int round = 0; round < 10; round++)
		{
			Assert.Throws<CryptographicException>(() => TextCryptography.Decrypt(altered, Key));
		}

		// Ten key derivations take seconds; ten length checks, microseconds.
		Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"{watch.Elapsed}");
	}
```

In `System.Net.Tests/TextGeneratorTests.cs`: in `Generate_DefaultLookup_ContainsExpectedCharacters` replace `Assert.Contains("!", TextGenerator.LookupCharacters);` with `Assert.Contains("-", TextGenerator.LookupCharacters);` and `Assert.Contains("_", TextGenerator.LookupCharacters);`; replace `LookupCharacters_NonAsciiTail_IsDecodedAsIntended` (lines 95-104) with:

```csharp
	[Fact] // defect: the default alphabet had non-ASCII characters (é, ç, µ, £…), unsafe in URLs, headers and file names
	public void LookupCharacters_AreTheUrlSafeAsciiAlphabet()
	{
		Assert.Equal(64, TextGenerator.LookupCharacters.Length);
		Assert.All(TextGenerator.LookupCharacters, static c => Assert.True(char.IsAsciiLetterOrDigit(c) || c is '-' or '_', $"'{c}'"));
	}
```

- [ ] **Step 2: Run, expect failure** — `LIBS="System.Net/System.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~TextCryptographyTests|FullyQualifiedName~TextGeneratorTests"` → FAIL: `HashPassword_EmptyPassword_Throws`, the 1 / 99 999 rows, `Decrypt_SaltOfAnotherLength_…` (elapsed seconds), `LookupCharacters_AreTheUrlSafeAsciiAlphabet`, `Generate_DefaultLookup_ContainsExpectedCharacters`.

- [ ] **Step 3: Implement**

`System.Net/TextCryptography.cs`: after `DefaultPasswordIterations` (line 69) add:

```csharp

	/// <summary>
	/// The lowest PBKDF2-HMAC-SHA256 iteration count <see cref="HashPassword(string, int)"/> accepts.
	/// </summary>
	public const int MinPasswordIterations = 100_000;
```

Replace lines 164-167 (the payload check in `Decrypt`):

```csharp
		// Checked before the key derivation (600 000 iterations): a value or salt Encrypt cannot have written fails at once.
		if (blob.Length < VersionSize + NonceSize + TagSize || blob[0] != FormatVersion || salt.Length != SaltSize)
		{
			throw new CryptographicException(Undecryptable);
		}
```

In `HashPassword`: the `<param name="password">` becomes "The password to hash. Cannot be empty."; `<param name="iterations">` "The PBKDF2 iteration count, from 100 000 (<see cref="MinPasswordIterations"/>) to 10 000 000. Defaults to <see cref="DefaultPasswordIterations"/>."; the exceptions become `<exception cref="ArgumentNullException"><paramref name="password"/> is <see langword="null"/>.</exception>`, `<exception cref="ArgumentException"><paramref name="password"/> is empty.</exception>`, `<exception cref="ArgumentOutOfRangeException"><paramref name="iterations"/> is below 100 000 or above 10 000 000.</exception>`; lines 206-207 become:

```csharp
		ArgumentException.ThrowIfNullOrEmpty(password);
		ArgumentOutOfRangeException.ThrowIfLessThan(iterations, MinPasswordIterations);
```

`System.Net/TextGenerator.cs`, replace lines 29-33:

```csharp
	/// <summary>
	/// The lookup characters used to generate random string: the 64 URL-safe ASCII characters (letters, digits, <c>-</c>
	/// and <c>_</c>), safe in URLs, headers and file names.
	/// </summary>
	public const string LookupCharacters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_";
```

- [ ] **Step 4: Run to green** — `LIBS="System.Net/System.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings (the pinned ciphertext tests and `LookupCharacters_HaveNoDuplicate` included).

- [ ] **Step 5: Docs** — `System.Net/README.md`: in the "**Passwords**" bullet (line 804-810) replace "or the count passed as `iterations` (1 to 10 000 000)" with "or the count passed as `iterations` (`MinPasswordIterations`, 100 000, to 10 000 000); an empty password throws `ArgumentException`"; in the "**Encryption**" bullet (line 801) after "and `ArgumentException` for a default `EncryptedValue`." add "A value or salt `Encrypt` cannot have written (too short, another version, a salt that is not 16 bytes) fails before the key derivation."; line 815 comment `// from TextGenerator.LookupCharacters` → `// from TextGenerator.LookupCharacters: A-Z, a-z, 0-9, '-' and '_'`.

- [ ] **Step 6: Commit**

```bash
git add System.Net System.Net.Tests
git commit -m "System.Net: HashPassword refuses an empty password and fewer than 100 000 iterations; Decrypt checks payload and salt before deriving; TextGenerator's alphabet is URL-safe ASCII"
```

---

### Task B.13: A losing transition exits nothing (B12)

**Files:**
- Modify: `System.Net/States/StateContext.cs:23-37` (class remarks), `:91-156` (`TransitionToState`, `TransitionArgs`), new property `TimeProvider`
- Modify tests: `System.Net.Tests/StateContextTests.cs:99-123` (helpers), new tests
- Modify docs: `System.Net/README.md:735-742`

**Interfaces:**
- Produces: `TransitionToState(TState)` order — `CanTransitionTo`, `OnStateTransitioning`, `StateTransitioning`, compare-and-swap (a lost race throws `InvalidOperationException` before any exit), exit of the previous state, enter of the new state, `OnStateTransitioned`, `StateTransitioned`.
- Produces: `protected virtual TimeProvider TimeProvider => TimeProvider.System;` — the clock of `StateTransitionEventArgs.TransitionTime` (global constraint: no `DateTimeOffset.UtcNow` in library code).

- [ ] **Step 1: Write the failing tests** — in `System.Net.Tests/StateContextTests.cs` replace the helper classes (lines 99-123) with:

```csharp
	private sealed class TestState(string name) : State<TestContext>
	{
		public string Name { get; } = name;

		public Action? OnExit { get; set; }

		protected override void OnEnteringStateContext(TestContext context) => context.Write($"Enter {Name}");

		protected override void OnExitingStateContext(TestContext context)
		{
			context.Write($"Exit {Name}");
			OnExit?.Invoke();
		}
	}

	private sealed class TestContext : StateContext<TestState>
	{
		public TestContext(TestState initialState) : base(initialState) { }

		public List<string> Log { get; } = [];

		public Func<TestState, bool>? Allow { get; init; }

		public TimeProvider? Clock { get; init; }

		protected override TimeProvider TimeProvider => Clock ?? base.TimeProvider;

		// Two transitions may log at once (ConcurrentTransitions_TheLoserExitsNothing).
		public void Write(string entry)
		{
			lock (Log)
			{
				Log.Add(entry);
			}
		}

		protected override bool CanTransitionTo(TestState newState) => Allow?.Invoke(newState) ?? true;

		protected override void OnStateTransitioning(TestState? currentState, TestState newState) =>
			Write($"OnTransitioning {currentState?.Name}->{newState.Name} current={CurrentState?.Name}");

		protected override void OnStateTransitioned(TestState? previousState, TestState currentState) =>
			Write($"OnTransitioned {previousState?.Name}->{currentState.Name} current={CurrentState.Name}");
	}

	private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => now;
	}

	[Fact] // defect: a transition that lost the race had already exited the previous state
	public void ConcurrentTransitions_TheLoserExitsNothing()
	{
		var a = new TestState("A");
		var context = new TestContext(a);
		using var started = new Barrier(2);
		using var exiting = new Barrier(2);
		int exits = 0;
		// Both transitions start from A; a loser that exits A would meet the winner at the exit.
		context.StateTransitioning += (_, _) => { _ = started.SignalAndWait(TimeSpan.FromSeconds(5)); };
		a.OnExit = () =>
		{
			_ = Interlocked.Increment(ref exits);
			_ = exiting.SignalAndWait(TimeSpan.FromSeconds(1));
		};
		Exception?[] failures = new Exception?[2];
		TestState[] targets = [new TestState("B"), new TestState("C")];

		Thread[] threads = [.. targets.Select((target, index) => new Thread(() =>
			failures[index] = Record.Exception(() => context.TransitionToState(target))))];
		Array.ForEach(threads, static thread => thread.Start());
		Array.ForEach(threads, static thread => thread.Join());

		Assert.Equal(1, exits);
		Assert.Single(failures, static failure => failure is InvalidOperationException);
		Assert.Single(failures, static failure => failure is null);
	}

	[Fact] // the transition time comes from the context's clock, never DateTimeOffset.UtcNow
	public void TransitionTime_ComesFromTheContextsTimeProvider()
	{
		DateTimeOffset now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
		var context = new TestContext(new TestState("A")) { Clock = new FixedTimeProvider(now) };
		DateTimeOffset? seen = null;
		context.StateTransitioned += (_, e) => seen = e.TransitionTime;

		context.TransitionToState(new TestState("B"));

		Assert.Equal(now, seen);
	}
```

- [ ] **Step 2: Run, expect failure** — `LIBS="System.Net/System.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~StateContextTests"` → FAIL: `error CS0115` (`TimeProvider`: no suitable member to override).

- [ ] **Step 3: Implement** — `System.Net/States/StateContext.cs`.

Class remarks lines 27-33 ("The state is replaced … raises no event.") become:

```csharp
/// the states' enter/exit methods all run on the calling thread outside any lock, so a handler may block on
/// work that reads <see cref="CurrentState"/> or transitions this context from another thread. The state is
/// replaced with an atomic compare-and-swap against the state the transition started from, before any state exits: a
/// transition whose swap finds the state already replaced throws <see cref="InvalidOperationException"/>, having run
/// only its pre-swap callbacks (<see cref="CanTransitionTo"/>, <see cref="OnStateTransitioning"/>,
/// <see cref="StateTransitioning"/>); the previous state's <see cref="IState.ExitStateContext"/> runs for the winner
/// only. Another thread can observe the new state before the previous state's exit and the new state's enter have
/// completed. A transition refused by <see cref="CanTransitionTo"/> runs none of the others and raises no event.
```

`TransitionToState` remarks (lines 94-97) become: "Order: <see cref="CanTransitionTo"/>, <see cref="OnStateTransitioning"/>, <see cref="StateTransitioning"/>, the swap, exit of the previous state, enter of the new state, <see cref="OnStateTransitioned"/>, <see cref="StateTransitioned"/>. An exception thrown before the swap leaves the current state unchanged; one thrown by the previous state's exit leaves the new state current, not entered." and the `<exception cref="InvalidOperationException">` ends "…This transition's own pre-swap callbacks may already have run; no state has exited."

Replace lines 129-142 (the pre-check, the exit, the swap and its check) with:

```csharp
		// Decided before any state exits: a transition that lost the race to a concurrent one exits nothing.
		TState? replaced = Interlocked.CompareExchange(ref _currentState, state, previousState);
		if (!ReferenceEquals(replaced, previousState))
		{
			throw CreateConcurrentTransitionException(previousState, state, replaced);
		}

		previousState?.ExitStateContext(_context);
		state.EnterStateContext(_context);
```

Replace `TransitionArgs` (lines 151-156) with:

```csharp
	private StateTransitionEventArgs TransitionArgs(TState? previousState, TState state) => new()
	{
		PreviousState = previousState,
		NewState = state,
		TransitionTime = TimeProvider.GetUtcNow()
	};

	/// <summary>
	/// The clock of <see cref="StateTransitionEventArgs.TransitionTime"/>: <see cref="TimeProvider.System"/> unless a
	/// derived context overrides it with the application's <see cref="System.TimeProvider"/> (or a fake one in a test).
	/// </summary>
	protected virtual TimeProvider TimeProvider => TimeProvider.System;
```

- [ ] **Step 4: Run to green** — `LIBS="System.Net/System.Net.csproj" TESTS="System.Net.Tests/System.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS (`TransitionToState_SingleThread_PreservesCallbackOrder` and `TransitionToState_StateChangedByTransitioningHandler_Throws` unchanged and green).

- [ ] **Step 5: Docs** — `System.Net/README.md:735-741` ("A transition runs, in order: …") becomes: "A transition runs, in order: `CanTransitionTo` (a refusal throws `InvalidOperationException` and runs nothing else), `OnStateTransitioning`, `StateTransitioning`, the swap, exit of the previous state, entry of the new state, `OnStateTransitioned`, `StateTransitioned`. No lock is held while user code runs. The swap is an atomic compare-and-swap against the state the transition started from, made before any state exits: when a concurrent transition replaced it first, this one throws `InvalidOperationException` and exits nothing (its pre-swap callbacks may already have run). The comparison is by reference, so a state replaced and then restored with the same instance is not detected. A state entered with a context of the wrong type throws `InvalidOperationException`. `TransitionTime` comes from the context's `TimeProvider` (override the protected property; `TimeProvider.System` by default)."

- [ ] **Step 6: Commit**

```bash
git add System.Net System.Net.Tests
git commit -m "System.Net: a state transition swaps before the previous state exits, so a losing transition exits nothing; the transition time comes from the context's TimeProvider"
```

---

### Task B.14: The correlation id is never the trace context (B13)

**Files:**
- Modify: `AspNetCore.Net/EventContextOptions.cs:28-32`
- Modify: `AspNetCore.Net/EventContextMiddleware.cs:17` (usings), `:29-36` (remarks), `:70-96`
- Modify tests: `AspNetCore.Net.Tests/EventContextOptionsTests.cs:7-13`, `AspNetCore.Net.Tests/EventContextMiddlewareTests.cs`, `AspNetCore.Net.Tests/RegistrationLifetimeTests.cs:50`
- Modify docs: `AspNetCore.Net/README.md:359,369,375-381`
- Pinned, unchanged: `Samples/Social.Api/Program.cs:35` (sets `X-Correlation-Id`, now the default).

**Interfaces:**
- Produces: `EventContextOptions.CorrelationIdHeaderName` — default `X-Correlation-Id`; setting `null`, white space or `traceparent` (any case) throws `ArgumentException`.
- Produces: the correlation id of a request — the correlation header (1-100 visible ASCII characters), else `Activity.Current.TraceId` (32 hex, W3C id format), else `Guid.NewGuid().ToString("N")`; always echoed under the correlation header name.

- [ ] **Step 1: Write the failing tests**

`AspNetCore.Net.Tests/EventContextOptionsTests.cs`, replace lines 7-13:

```csharp
    [Fact]
    public void DefaultCorrelationIdHeaderName_IsXCorrelationId()
    {
        var options = new EventContextOptions();

        Assert.Equal("X-Correlation-Id", options.CorrelationIdHeaderName);
    }

    [Theory] // defect: traceparent, the trace context, was the default correlation header
    [InlineData("traceparent")]
    [InlineData("TraceParent")]
    [InlineData(" ")]
    public void CorrelationIdHeaderName_TraceParentOrBlank_IsRefused(string name) =>
        Assert.ThrowsAny<ArgumentException>(() => new EventContextOptions { CorrelationIdHeaderName = name });
```

`AspNetCore.Net.Tests/EventContextMiddlewareTests.cs`: first rename the header the tests send, then fix the expectations of a rejected or missing header:

```bash
perl -pi -e 's/"traceparent"/"X-Correlation-Id"/g' AspNetCore.Net.Tests/EventContextMiddlewareTests.cs AspNetCore.Net.Tests/RegistrationLifetimeTests.cs
```

Replace `CorrelationHeader_LongerThanTheEventColumns_IsRejected` (lines 14-25) with:

```csharp
	[Theory] // a longer header failed every event append; a rejected one is replaced, never echoed
	[InlineData(100, true)]
	[InlineData(101, false)]
	public async Task CorrelationHeader_LongerThanTheEventColumns_IsRejected(int length, bool kept)
	{
		string value = new('a', length);

		(CorrelationContext seen, HttpContext context) = await InvokeAsync(new() { ["X-Correlation-Id"] = value });

		Assert.Equal(kept, seen.CorrelationId == value);
		Assert.Equal(seen.CorrelationId, context.Response.Headers["X-Correlation-Id"]);
	}
```

In `RejectedCorrelationHeader_FallsBackToTheActivity` replace `Assert.Equal(activity.Id, seen.CorrelationId);` with `Assert.Equal(activity.TraceId.ToHexString(), seen.CorrelationId);`. Add before `private static async Task<(CorrelationContext Seen, HttpContext Context)> InvokeAsync`:

```csharp
	[Fact] // B13: no header and no activity: a new identifier, never none
	public async Task NoHeaderNoActivity_IsANewGuid()
	{
		(CorrelationContext seen, HttpContext context) = await InvokeAsync(new());

		Assert.True(Guid.TryParseExact(seen.CorrelationId, "N", out _), seen.CorrelationId);
		Assert.Equal(seen.CorrelationId, context.Response.Headers["X-Correlation-Id"]);
	}

	[Fact] // defect: the traceparent header (55 characters of trace context) was the correlation id
	public async Task TraceParentHeader_IsNeverTheCorrelation()
	{
		using Activity activity = new Activity("b13").SetIdFormat(ActivityIdFormat.W3C).Start();

		(CorrelationContext seen, HttpContext context) = await InvokeAsync(new() { ["traceparent"] = activity.Id! });

		Assert.Equal(activity.TraceId.ToHexString(), seen.CorrelationId);
		Assert.Equal(32, seen.CorrelationId!.Length);
		Assert.False(context.Response.Headers.ContainsKey("traceparent"));
	}
```

- [ ] **Step 2: Run, expect failure** — `LIBS="AspNetCore.Net/AspNetCore.Net.csproj" TESTS="AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh "FullyQualifiedName~EventContext|FullyQualifiedName~RegistrationLifetimeTests"` → FAIL: the default is `traceparent`, `traceparent` is accepted, a missing header gives `null`, the fallback is `activity.Id` (55 characters).

- [ ] **Step 3: Implement**

`AspNetCore.Net/EventContextOptions.cs`, replace lines 28-32:

```csharp
	/// <summary>
	/// Gets or sets the name of the HTTP header that carries the correlation identifier. The default value is
	/// <c>X-Correlation-Id</c>.
	/// </summary>
	/// <remarks><c>traceparent</c> is refused: it carries the W3C trace context, which is the trace's, never a correlation
	/// identifier.</remarks>
	/// <exception cref="ArgumentException">The value is <see langword="null"/>, white space or <c>traceparent</c>.</exception>
	public string CorrelationIdHeaderName
	{
		get;
		set
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(value);
			field = string.Equals(value, TraceParentHeaderName, StringComparison.OrdinalIgnoreCase)
				? throw new ArgumentException("The traceparent header carries the trace context, not a correlation identifier.", nameof(value))
				: value;
		}
	} = "X-Correlation-Id";

	private const string TraceParentHeaderName = "traceparent";
```

`AspNetCore.Net/EventContextMiddleware.cs`: add `using System.Globalization;` after `using System.Diagnostics;`; remarks lines 29-36: "…reads correlation and causation IDs from incoming HTTP headers or the current activity…" → "…reads the correlation id from its header, else the trace id of the current activity (32 hex digits), else a new identifier (a GUID, 32 hex digits), and the causation id from its header…"; "…the correlation falls back to the current activity's id." → "…the correlation falls back to the activity's trace id or a new identifier. The trace context (`traceparent`) is never a correlation identifier." Replace lines 70-96:

```csharp
		// The correlation header, else the trace id of the current activity, else a new identifier: never the trace context.
		string correlationValue =
			Identifier(ReadHeaderValue(context, options.CorrelationIdHeaderName))
			?? (Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity
				? activity.TraceId.ToHexString()
				: Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));

		string? causationValue = Identifier(ReadHeaderValue(context, options.CausationIdHeaderName));

		var eventContext = new CorrelationContext
		{
			CorrelationId = correlationValue,
			CausationId = causationValue
		};

		using IDisposable _ = _contextAccessor.BeginScope(eventContext);

		context.Response.Headers[options.CorrelationIdHeaderName] = correlationValue;
		context.Response.OnStarting(
			static state =>
			{
				(HttpResponse response, string name, string value) = ((HttpResponse, string, string))state;
				response.Headers[name] = value;
				return Task.CompletedTask;
			},
			(context.Response, options.CorrelationIdHeaderName, correlationValue));
```

- [ ] **Step 4: Run to green** — `LIBS="AspNetCore.Net/AspNetCore.Net.csproj" TESTS="AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash .superpowers/sdd/release-1012/green.sh` → PASS, 0 warnings.

- [ ] **Step 5: Docs** — `AspNetCore.Net/README.md`: line 359 `options.CorrelationIdHeaderName = "traceparent";  // default` → `options.CorrelationIdHeaderName = "X-Correlation-Id";  // default; "traceparent" is refused`; line 369 `// From the correlation header, else Activity.Current.Id (the W3C traceparent when the id format is W3C)` → `// From the correlation header, else the activity's trace id (32 hex), else a new GUID ("N")`; lines 375-376 "- the **correlation** identifier: the first value of the correlation header, else `Activity.Current?.Id`; it is echoed" → "- the **correlation** identifier: the first value of the correlation header, else the trace id of `Activity.Current` (32 hex digits, W3C id format), else a new GUID (`N` format) — never the `traceparent` trace context, which tracing keeps separately; it is always echoed"; line 380 "…the correlation falls back to `Activity.Current.Id`," → "…the correlation falls back to the activity's trace id or a new GUID,".

- [ ] **Step 6: Commit**

```bash
git add AspNetCore.Net AspNetCore.Net.Tests
git commit -m "AspNetCore.Net: the correlation header defaults to X-Correlation-Id, falls back to the trace id or a new GUID, and is never traceparent"
```

---

### Task B.15: AOT probe exercises

**Files:**
- Modify: `AotProbe/Program.cs:442` (`ExerciseValidations`), after `:1108` (validators of `ProbeOrder`)
- Modify: `AotProbe.Web/Program.cs:21-32` (registration), `:79-82` (new checks), `:150-161` (routes)

**Interfaces:**
- Consumes: `RunsAfterFailedAttributesAttribute` (B.8), `IExceptionStatusMapper` (B.4), JSON-name keys (B.9), redirect writing (B.3).

- [ ] **Step 1: Write the exercises**

`AotProbe/Program.cs:442` `Require(validator.Validate(new ProbeOrder()).Count == 2, "generated attribute validator reports both errors");` →

```csharp
		// The rule runs once the attributes pass; the audit, marked [RunsAfterFailedAttributes], runs anyway.
		Require(validator.Validate(new ProbeOrder()).Count == 3, "attribute errors and the audit, without the rule");
```

and after `ProbeOrder` (line 1108) add:

```csharp

/// <summary>Runs once ProbeOrder's attributes pass.</summary>
internal sealed class ProbeOrderRule : Validator<ProbeOrder>
{
	public override IReadOnlyCollection<ValidationResult> Validate(ProbeOrder instance) =>
		instance.Name is null ? [new ValidationResult("the rule ran on a missing name")] : [];
}

/// <summary>Runs even when ProbeOrder's attributes fail.</summary>
[RunsAfterFailedAttributes]
internal sealed class ProbeOrderAudit : Validator<ProbeOrder>
{
	public override IReadOnlyCollection<ValidationResult> Validate(ProbeOrder instance) =>
		instance.Name is null ? [new ValidationResult("audit")] : [];
}
```

`AotProbe.Web/Program.cs`: after `.AddSingleton<CommitLog>()` (line 28) add `.AddSingleton<IExceptionStatusMapper, ProbeStatusMapper>()`. In the routes (after line 155, the `/missing/{id}` route) add:

```csharp
		app.MapGet("/files/{name}", (string name) => ReadFile(name)).WithXResultSupport();
		app.MapGet("/moved", () => Result.Success(HttpStatusCode.Found).WithLocation(new Uri("/hello/ada", UriKind.Relative))).WithXResultSupport();
```

and, as a member of the same routes class:

```csharp
	// The application maps a missing file to 404 (IExceptionStatusMapper); the built-in mapping answers 500.
	private static Result<string> ReadFile(string name) => throw new FileNotFoundException("No such file.", name);
```

After the `missing` check (line 79-82) add:

```csharp
// The application's exception mapping, consulted first.
using (HttpResponseMessage file = await http.GetAsync(new Uri("/files/report.pdf", UriKind.Relative)).ConfigureAwait(false))
{
	Expect(file, HttpStatusCode.NotFound, "application/problem+json", "mapped exception");
}

// A redirect: its status and Location, no body.
using (HttpClient noRedirect = new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri("http://127.0.0.1:5199") })
using (HttpResponseMessage moved = await noRedirect.GetAsync(new Uri("/moved", UriKind.Relative)).ConfigureAwait(false))
{
	Check(moved.StatusCode == HttpStatusCode.Found, $"moved status {(int)moved.StatusCode}");
	Check(moved.Headers.Location?.OriginalString == "/hello/ada", $"moved location '{moved.Headers.Location}'");
	Check((await moved.Content.ReadAsByteArrayAsync().ConfigureAwait(false)).Length == 0, "moved body is empty");
}
```

and in the `badSignup` block (lines 62-65) add after `Expect(…)`: `Check((await badSignup.Content.ReadAsStringAsync().ConfigureAwait(false)).Contains("\"email\":[", StringComparison.Ordinal), "signup error keyed by its JSON name");`. At the end of the file add:

```csharp

/// <summary>The application's mapping: a missing file is a 404 (the built-in mapping answers 500).</summary>
internal sealed class ProbeStatusMapper : IExceptionStatusMapper
{
	public bool TryGetStatusCode(Exception exception, out HttpStatusCode statusCode)
	{
		statusCode = HttpStatusCode.NotFound;
		return exception is FileNotFoundException;
	}
}
```

- [ ] **Step 2: Run** — `bash .superpowers/sdd/release-1012/aot.sh` → no `IL2xxx`/`IL3xxx`/`X??nnn`/`HNRnnn` line, `RUN AotProbe … EXIT 0`, `RUN AotProbe.Web … EXIT 0` (`AotProbe.Web: all checks passed`), `probe exit: 0`. On a failure, read `.superpowers/sdd/release-1012/run-AotProbe.Web.log` (`FAIL …` lines) and fix the cause in the library, not the check.

- [ ] **Step 3: Commit**

```bash
git add AotProbe AotProbe.Web
git commit -m "AOT probes: RunsAfterFailedAttributes, IExceptionStatusMapper, an empty-body redirect and JSON-name error keys under Native AOT"
```

---

### Task B.16: Full verification and pull request

- [ ] **Step 1: Libraries and unit tests**

```bash
LIBS="System.Net/System.Net.csproj System.Validations/System.Validations.csproj System.Generators/System.Generators.csproj System.Rests/System.Rests.csproj System.Handlers/System.Handlers.csproj System.Events/System.Events.csproj AspNetCore.Net/AspNetCore.Net.csproj AspNetCore.Mvc/AspNetCore.Mvc.csproj AspNetCore.AsyncPaged/AspNetCore.AsyncPaged.csproj System.Net.Benchmarks/System.Net.Benchmarks.csproj AspNetCore.Benchmarks/AspNetCore.Benchmarks.csproj" \
TESTS="System.Net.Tests/System.Net.Tests.csproj System.Validations.Tests/System.Validations.Tests.csproj System.Generators.Tests/System.Generators.Tests.csproj System.Rests.Tests/System.Rests.Tests.csproj System.Handlers.Tests/System.Handlers.Tests.csproj System.Events.Tests/System.Events.Tests.csproj AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj AspNetCore.AsyncPaged.Tests/AspNetCore.AsyncPaged.Tests.csproj" \
bash .superpowers/sdd/release-1012/green.sh
```

→ every library `0 Warning(s) 0 Error(s)`, every test project `Passed!`. No integration suite covers this section (no database code changes); `integration.sh` is not run here.

- [ ] **Step 2: AOT** — `bash .superpowers/sdd/release-1012/aot.sh` → `probe exit: 0`, no trim/AOT/generator warning.

- [ ] **Step 3: Snapshots and docs** — `git status` shows no `*.received.txt`; `git diff master --stat -- '*.approved.txt'` lists only `Xpandables.Validations.approved.txt` (B.8, B.9) and `Xpandables.AspNetCore.Mvc.approved.txt` (B.10). `grep -rn "traceparent\"; *// default\|Success(null)\|KeyNotFoundException\` | 404\|3xx included" System.Net/README.md AspNetCore.Net/README.md RESULT_PATTERN.md` prints nothing.

- [ ] **Step 4: Pull request** (the controller pushes and opens it)

Title: `10.1.3 B: Result, exception map, validation, MVC and correlation hardening`

Body:

```markdown
Section B of `docs/superpowers/specs/2026-11-10-xpandables-10.1.3-production-hardening-design.md`.

- B1 a `null` converts to 404; `Result.Success` refuses `null`; `NoContent<T>` carries no value
- B2 `Merge` keeps the failure, then the higher failure
- B3 a failure is 4xx/5xx; redirects are written with `Location` and no body; the unit of work commits them
- B4 server bugs answer 500, upstream failures 502/504, lost races 409; `IExceptionStatusMapper` first
- B5 the endpoint filter writes a 499 on a live request as 500
- B6 custom validators run after the attribute rules pass unless `[RunsAfterFailedAttributes]`; error keys are JSON names
- B7 MVC gates input-formatter messages by environment; the result's status wins
- B8 the response is cleared before an error; 204/304 never carry a body
- B9 4xx logged at Information without values, 5xx at Error with the exception
- B10 `MemoryAwareCache` sweeps by default, expires on read, builds once per key
- B11 `HashPassword` ≥ 100 000 iterations and a non-empty password; `Decrypt` checks before deriving; ASCII `TextGenerator`
- B12 a losing state transition exits nothing
- B13 correlation: `X-Correlation-Id`, else trace id, else GUID; never `traceparent`

Verification: green.sh (11 libraries, 9 test projects), aot.sh (both probes exit 0).

🤖 Generated with [Claude Code](https://claude.com/claude-code)
```

---

## Coverage

| Id | Task |
|---|---|
| B1 | B.1 |
| B2 | B.2 |
| B3 | B.3 (status classes, `Location`, redirects in the filter); B.4 (a redirect from a mapped exception in the middleware); B.10 (MVC) |
| B4 | B.4 |
| B5 | B.5 (endpoint filter); B.10 (MVC) |
| B6 | B.8 (composite and `[RunsAfterFailedAttributes]`); B.9 (JSON-name keys) |
| B7 | B.10 |
| B8 | B.3 (204/304 without body); B.6 (response cleared); B.10 (MVC 204) |
| B9 | B.7 |
| B10 | B.11 |
| B11 | B.12 |
| B12 | B.13 |
| B13 | B.14 |

## Spec issues

1. **B4 `EventStreamConcurrencyException` → 409.** System.Net cannot name it: System.Events references System.Net (`System.Events/System.Events.csproj:28`), not the reverse. The plan maps it in `AspNetCore.Net/Http/HttpResultContext.cs` (after the application's mapper, before `GetHttpStatusCode`), which AspNetCore.Net can do (`AspNetCore.Net/AspNetCore.Net.csproj:25`). `exception.GetHttpStatusCode()` called directly returns 500 for it.
2. **B4 `OperationCanceledException` caused by a `TimeoutException`.** The spec lists OCE as 499/500 and "everything else 500"; the code maps an OCE wrapping a `TimeoutException` (an `HttpClient` timeout) to 504 (`System.Net/ExceptionExtensions.cs:170`, pinned by `AspNetCore.Net.Tests/AspNetCoreCorrectnessTests.cs:275-288`). The plan keeps 504, consistent with `TimeoutException` → 504 and the `HttpRequestException` timeout rule.
3. **B4 `GetException` round trip.** B4 makes `ArgumentException`, `KeyNotFoundException`, `NotSupportedException`, `InvalidDataException`, `NotImplementedException` 500, which breaks the documented `code.GetException(m).GetHttpStatusCode() == code` (`System.Net/HttpStatusCodeExtensions.cs:402-409`, test `HttpStatusCodeExtensionsTests.cs:370-374`). The plan has `GetException` return a `ResultException` carrying the code for every 4xx/5xx without a BCL meaning, and keeps the invariant.
4. **B4 "TimeoutException → 504 (server side)".** `System.Rests/RestClient.cs:304` falls back to `GetHttpStatusCode` on the client; the plan adds `TimeoutException → 408` there so the client side is unchanged.
5. **B1 `Result.NotFound<TValue>()`** does not exist (only `NotFound<TValue>(string key, string message)`, `System.Net/Results/ResultMethods.cs:135`); the plan adds the parameterless overload. `Try`/`TryAsync` and System.Rests passed possibly-null values to `Result.Success` (`ResultExtensions.cs:196,280`, `IRestRequest.cs:59,92`): they keep a `null` as a success without a value instead of throwing.
6. **B6 "[JsonPropertyName] wins … applied at run time by ValidationResultExtensions".** `ValidationResultExtensions` (System.Net) sees only BCL `ValidationResult`s and no type metadata (no reflection), so it cannot find `[JsonPropertyName]`. The plan has the generated attribute validator name such members by their JSON path (`$.json_name`, attribute errors and `IValidatableObject` results), which `ValidationResultExtensions` keeps unconverted (minus `$.`). A hand-written validator names such a member the same way.
7. **B6 "unless the validator is marked [RunsAfterFailedAttributes]".** Reading the attribute at run time is reflection; the plan compiles the mark into the generated attribute validator (`RunsAfterFailure` type tests). Only validators that the type's assembly registers through `AddX{Assembly}Validators()` are recognized (the same limit as `[ReplacesAttributeValidation]`).
8. **B7 "binder messages".** MVC's model state does not record where an error came from: the messages of `ModelBindingMessageProvider` ("The value 'x' is not valid for Id.") are indistinguishable from validation messages. The plan gates the input formatters' errors (keyed by JSON path, `$…`, whose messages carry CLR types and positions); errors carrying an exception already get MVC's generic text.
9. **B13 `EventContextOptions.CorrelationHeader`.** The property is `CorrelationIdHeaderName` (`AspNetCore.Net/EventContextOptions.cs:32`); the plan keeps that name and changes its default. "traceparent is never used" is enforced by refusing that header name in the setter.
10. **Clock constraint outside the spec's B text.** `WeakCacheEntry(T)` and `IsExpired(TimeSpan)` read `DateTime.UtcNow` (`System.Net/WeakCacheEntry.cs:38,71`) and `StateContext` reads `DateTimeOffset.UtcNow` (`System.Net/States/StateContext.cs:155`); B.11 and B.13 move them to the caller's / the context's `TimeProvider` per the global constraint.
