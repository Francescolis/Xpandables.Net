# AspNetCore.Mvc review Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Xpandables.AspNetCore.Mvc renders every MVC failure, `[ApiController]` included, as the same problem details,
keeps model-level and message-less errors, registers idempotently, and leaves content negotiation to the application.

**Architecture:**
- `ControllerResultMvcOptions` configures `MvcOptions` (the two filters only) and `ApiBehaviorOptions` (an
  invalid-model response that carries a `Result`, so the existing always-run `ControllerResultFilter` converts it).
- `MvcResultExtensions` maps MVC's model-level key `""` to System.Net's `ValidationResultExtensions.ObjectLevelKey` (`$`)
  and back, and gives a message-less error MVC's fallback text.

**Tech Stack:** .NET 10, ASP.NET Core MVC, xUnit 2.9.3, PublicApiGenerator 11.5.4, Docker (`mcr.microsoft.com/dotnet/sdk:10.0`).

**Spec:** `docs/superpowers/specs/2026-10-02-aspnetcore-mvc-review-design.md`

## Global Constraints

- **Owner rulings:**
  - content negotiation is the application's (`RespectBrowserAcceptHeader` / `ReturnHttpNotAcceptable` are no longer
    set);
  - one error format, `[ApiController]` included.
- **Fallback text:** a message-less model error becomes MVC's text `"The input was not valid."`; the exception message is
  never used.
- **AOT:** the package is not AOT-compatible (MVC is not); no AOT work.
- **Forbidden:** no `[Obsolete]`, no `Justification = "<Pending>"`.
- **Breaking changes** are free (10.1.0 is unreleased) and documented in BREAKING-CHANGES.md, MIGRATION.md and
  CHANGELOG.md.
- **Tests** run in the .NET SDK container (`$W/green.sh`), with 0 warnings (TreatWarningsAsErrors).
- **Commits** end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Nothing is pushed. The owner chooses
  the merge.
- **Final review:** every finding is fixed, minors included.

## Review Focus

1. **System.Text.Json's root key.** A model state that already uses `$` (a JSON body that failed to deserialize) keeps
   its errors under `$`, merged with any model-level error. (Task 3 test `ToResult_RootAndModelLevelErrors_ShareTheObjectLevelKey`.)
2. **Your own invalid-model factory.** An application that sets `ApiBehaviorOptions.InvalidModelStateResponseFactory`
   after `AddXControllerResultMvcOptions()` keeps its own factory: the documented way back to MVC's response. (Task 2
   test `AnApplicationFactory_ConfiguredAfter_Wins`.)
3. **Several errors on one key.** A key with several errors, one of them message-less, keeps them all in order, with the
   fallback text in place of the empty one. (Task 3 test `ToResult_SeveralErrorsOnAKey_AreKeptInOrder`.)
4. **Round trip.** `$` errors round-trip: `ModelState` → `Result` → `ModelState` puts them back under the model level
   (`""`). (Task 3 test `ModelLevelErrors_RoundTrip`.)
5. **An existing caller of the old shape.** A filter of the application that reads `options.Filters` sees both of
   ours, each once, after two registrations. (Task 2 test `AddXControllerResultMvcOptions_CalledTwice_AddsEachFilterOnce`.)

## Rulings taken while planning

- **P1 — Merged keys.** `""` and `$` in one model state merge under `$`. `ElementCollection.With` takes each key once,
  so `ToResult` groups by the mapped key, keeping the model state's order.

---

### Task 0: Workspace

- [ ] **Step 1:**
  - Resolve the workspace with `sdd-workspace` and copy the scratchpad `green.sh` into it.
  - Ledger first line: `# SDD ledger — plan: docs/superpowers/plans/2026-10-02-aspnetcore-mvc-review.md`, then P1 as a
    `Task 0: Ruling:` line.
- [ ] **Step 2: Baseline.** Run
  `LIBS="AspNetCore.Mvc/AspNetCore.Mvc.csproj" TESTS="AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj" bash $W/green.sh`.
  Expected: 0 warnings, 21 tests pass.

---

### Task 1: Public API snapshot and no-`[Obsolete]` guard

**Files:**
- Modify: `AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj`
- Create:
  - `AspNetCore.Mvc.Tests/PublicApiSnapshotTests.cs`
  - `AspNetCore.Mvc.Tests/NoObsoleteMemberTests.cs`
  - `AspNetCore.Mvc.Tests/PublicApi/Xpandables.AspNetCore.Mvc.approved.txt`

**Interfaces:** Produces the approved snapshot that Tasks 2 and 3 update deliberately.

- [ ] **Step 1: The csproj.**
  - Add `<PackageReference Include="PublicApiGenerator" Version="11.5.4" />` to the package `ItemGroup`.
  - Add a new `ItemGroup`:

```xml
  <ItemGroup>
    <AssemblyAttribute Include="System.Reflection.AssemblyMetadataAttribute">
      <_Parameter1>MvcTestsSourceDir</_Parameter1>
      <_Parameter2>$(MSBuildThisFileDirectory)</_Parameter2>
    </AssemblyAttribute>
  </ItemGroup>
```

- [ ] **Step 2: The guards.**
  - **`PublicApiSnapshotTests.cs`:** copy `System.Validations.Tests/PublicApiSnapshotTests.cs` (license header included)
    with these replacements:
    - namespace `AspNetCore.Mvc.Tests`;
    - files `Xpandables.AspNetCore.Mvc.approved.txt` / `.received.txt`;
    - `Snapshot(typeof(Microsoft.AspNetCore.Mvc.ControllerResultMvcOptions).Assembly)`;
    - metadata key `MvcTestsSourceDir`;
    - every "Xpandables.Validations" → "Xpandables.AspNetCore.Mvc";
    - "(System.Validations review)" → "(AspNetCore.Mvc review)".
  - **`NoObsoleteMemberTests.cs`:** copy `System.Validations.Tests/NoObsoleteMemberTests.cs` with these replacements:
    - namespace `AspNetCore.Mvc.Tests`;
    - test `XpandablesAspNetCoreMvc_DeclaresNoObsoleteMember`;
    - assembly `typeof(Microsoft.AspNetCore.Mvc.ControllerResultMvcOptions).Assembly`.
- [ ] **Step 3: Run.** Run
  `LIBS="" TESTS="AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj" bash $W/green.sh`.
  Expected: the snapshot fails and writes the received file; everything else passes.
- [ ] **Step 4: Approve.** Read the received file (the current API), rename it to `.approved.txt`, and rerun. Expected:
  23 tests pass.
- [ ] **Step 5: Commit.** `git commit -m "AspNetCore.Mvc: public API snapshot and no-[Obsolete] guard"`.

---

### Task 2: Options and registration — negotiation left alone, `[ApiController]` unified, idempotent

**Files:**
- Modify: `AspNetCore.Mvc/ControllerResultMvcOptions.cs`
- Modify: `AspNetCore.Mvc/ControllerResultServiceCollectionExtensions.cs`
- Test: `AspNetCore.Mvc.Tests/ControllerResultTests.cs`
- Test: update the approved snapshot

**Interfaces:**
- Produces: `public sealed class ControllerResultMvcOptions : IConfigureOptions<MvcOptions>, IConfigureOptions<ApiBehaviorOptions>`
  with `public void Configure(ApiBehaviorOptions options)`.

- [ ] **Step 1: Write the failing tests.** Add them to `ControllerResultTests.cs` before the private helpers:

```csharp
	[Fact] // owner ruling: content negotiation is the application's
	public void ControllerResultMvcOptions_LeavesContentNegotiationAlone()
	{
		MvcOptions options = new();

		new ControllerResultMvcOptions().Configure(options);

		Assert.False(options.RespectBrowserAcceptHeader);
		Assert.False(options.ReturnHttpNotAcceptable);
	}

	[Fact] // review: a second registration added the filters twice; review focus 5
	public void AddXControllerResultMvcOptions_CalledTwice_AddsEachFilterOnce()
	{
		var services = new ServiceCollection();
		services.AddControllers();
		services.AddXControllerResultMvcOptions().AddXControllerResultMvcOptions();
		using ServiceProvider provider = services.BuildServiceProvider();

		MvcOptions options = provider.GetRequiredService<IOptions<MvcOptions>>().Value;

		Assert.Single(options.Filters, filter => filter is TypeFilterAttribute { ImplementationType.Name: "ControllerResultFilter" });
		Assert.Single(options.Filters, filter => filter is TypeFilterAttribute { ImplementationType.Name: "ControllerResultValidationFilterAttribute" });
	}

	[Fact] // owner ruling: [ApiController]'s automatic 400 is the same problem details as every other failure
	public async Task ApiControllerInvalidModel_IsTheResultProblemDetails()
	{
		var services = new ServiceCollection();
		services.AddControllers();
		services.AddXControllerResultMvcOptions();
		using ServiceProvider provider = services.BuildServiceProvider();
		ApiBehaviorOptions behavior = provider.GetRequiredService<IOptions<ApiBehaviorOptions>>().Value;
		HttpContext context = CreateContext();
		ActionContext actionContext = new(context, new RouteData(), new ActionDescriptor());
		actionContext.ModelState.AddModelError("Name", "Name is required.");
		actionContext.ModelState.AddModelError(string.Empty, "Start must precede End.");

		IActionResult response = behavior.InvalidModelStateResponseFactory(actionContext);
		ResultExecutingContext executing = new(actionContext, [], response, controller: new object());
		await new ControllerResultFilter().OnResultExecutionAsync(executing, () => Task.FromResult<ResultExecutedContext>(null!));

		ObjectResult objectResult = Assert.IsAssignableFrom<ObjectResult>(executing.Result);
		HttpValidationProblemDetails problem = Assert.IsType<HttpValidationProblemDetails>(objectResult.Value);
		Assert.Equal(StatusCodes.Status400BadRequest, objectResult.StatusCode);
		Assert.Equal(["Name is required."], problem.Errors["Name"]);
		Assert.Equal(["Start must precede End."], problem.Errors["$"]);
	}

	[Fact] // review focus 2: the documented way back to MVC's own response
	public void AnApplicationFactory_ConfiguredAfter_Wins()
	{
		Func<ActionContext, IActionResult> mine = static _ => new StatusCodeResult(StatusCodes.Status422UnprocessableEntity);
		var services = new ServiceCollection();
		services.AddControllers();
		services.AddXControllerResultMvcOptions();
		services.Configure<ApiBehaviorOptions>(options => options.InvalidModelStateResponseFactory = mine);
		using ServiceProvider provider = services.BuildServiceProvider();

		Assert.Same(mine, provider.GetRequiredService<IOptions<ApiBehaviorOptions>>().Value.InvalidModelStateResponseFactory);
	}
```

- [ ] **Step 2: Run them to verify they fail.** Run
  `LIBS="" TESTS="AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj" bash $W/green.sh "FullyQualifiedName~ControllerResultTests"`.
  Expected failures:
  - `LeavesContentNegotiationAlone` (both are true);
  - `CalledTwice` (two of each);
  - `ApiControllerInvalidModel` (`ValidationProblemDetails`, not exactly `HttpValidationProblemDetails`).

  `AnApplicationFactory…` passes: it is a pin.
- [ ] **Step 3: Implement.** `ControllerResultMvcOptions.cs` becomes, with the header and `using`s kept plus
  `using Microsoft.AspNetCore.Http;`:

```csharp
/// <summary>
/// Plugs the Xpandables result filters into MVC, and makes <c>[ApiController]</c>'s invalid-model response a
/// <see cref="System.Results.Result"/> like every other failure.
/// </summary>
/// <remarks>It adds <see cref="ControllerResultValidationFilterAttribute"/> and <see cref="ControllerResultFilter"/>, and
/// sets <see cref="ApiBehaviorOptions.InvalidModelStateResponseFactory"/>; <see cref="ControllerResultFilter"/> turns
/// either failure into the same problem details. It changes nothing else: endpoint routing and content negotiation stay
/// the application's.</remarks>
public sealed class ControllerResultMvcOptions : IConfigureOptions<MvcOptions>, IConfigureOptions<ApiBehaviorOptions>
{
	/// <inheritdoc/>
	public void Configure(MvcOptions options)
	{
		ArgumentNullException.ThrowIfNull(options);

		_ = options.Filters.Add<ControllerResultValidationFilterAttribute>();
		_ = options.Filters.Add<ControllerResultFilter>(int.MinValue);
	}

	/// <inheritdoc/>
	/// <remarks><c>[ApiController]</c> answers an invalid model before the action filters run: the answer is the model
	/// state as a <see cref="System.Results.Result"/>, so it becomes the same problem details as every other failure.
	/// Set the factory after <c>AddXControllerResultMvcOptions()</c> to keep MVC's own response.</remarks>
	public void Configure(ApiBehaviorOptions options)
	{
		ArgumentNullException.ThrowIfNull(options);

		options.InvalidModelStateResponseFactory = static context => new BadRequestObjectResult(context.ModelState.ToResult());
	}
}
```

  In `ControllerResultServiceCollectionExtensions.cs`, add `using Microsoft.Extensions.DependencyInjection.Extensions;`.
  The method becomes:

```csharp
	/// <summary>
	/// Adds the MVC integration of Xpandables results: the result filters and <c>[ApiController]</c>'s invalid-model
	/// response (see <see cref="ControllerResultMvcOptions"/>).
	/// </summary>
	/// <remarks>Calling it again adds nothing more.</remarks>
	/// <param name="services">The service collection.</param>
	/// <returns>The service collection, for chaining.</returns>
	public static IServiceCollection AddXControllerResultMvcOptions(this IServiceCollection services)
	{
		ArgumentNullException.ThrowIfNull(services);

		services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<MvcOptions>, ControllerResultMvcOptions>());
		services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<ApiBehaviorOptions>, ControllerResultMvcOptions>());
		return services;
	}
```

- [ ] **Step 4: Run the tests to verify they pass.**
  - Run the Step 2 command, then the whole project.
  - The snapshot fails: review the received diff. Expected: `ControllerResultMvcOptions` gains
    `IConfigureOptions<ApiBehaviorOptions>` and `Configure(ApiBehaviorOptions)`. Approve it and rerun.
  - Expected: all pass and 0 warnings.
- [ ] **Step 5: Commit.**
  `git commit -m "AspNetCore.Mvc: [ApiController] invalid models answered as Result problem details, content negotiation left to the application, idempotent registration"`.

---

### Task 3: `MvcResultExtensions` — the object-level key, the fallback text, docs

**Files:**
- Modify: `AspNetCore.Mvc/MvcResultExtensions.cs`
- Test: `AspNetCore.Mvc.Tests/MvcResultExtensionsTests.cs`

**Interfaces:** Consumes `System.Collections.ValidationResultExtensions.ObjectLevelKey` (System.Net, `"$"`).

- [ ] **Step 1: Write the failing tests.** Add them to `MvcResultExtensionsTests.cs` before its private helpers, or at the
  end of the class if there are none:

```csharp
	[Fact] // review: MVC keys a model-level error "", the Result errors "$" (ValidationResultExtensions.ObjectLevelKey)
	public void ToResult_ModelLevelError_IsKeptUnderTheObjectLevelKey()
	{
		ModelStateDictionary modelState = new();
		modelState.AddModelError(string.Empty, "Start must precede End.");

		Result result = modelState.ToResult();

		Assert.True(result.Errors.TryGetEntry(ValidationResultExtensions.ObjectLevelKey, out ElementEntry entry));
		Assert.Equal("Start must precede End.", entry.Values.ToString());
	}

	[Fact] // review: a binding exception has no message, so the error vanished from the problem details
	public void ToResult_ErrorWithoutMessage_GetsMvcsFallbackText()
	{
		ModelStateDictionary modelState = new();
		Assert.True(modelState.TryAddModelException("Quantity", new InvalidOperationException("server detail")));

		Result result = modelState.ToResult();

		Assert.True(result.Errors.TryGetEntry("Quantity", out ElementEntry entry));
		Assert.Equal("The input was not valid.", entry.Values.ToString());
	}

	[Fact] // review focus 1: System.Text.Json's root key and MVC's model level share the object-level key
	public void ToResult_RootAndModelLevelErrors_ShareTheObjectLevelKey()
	{
		ModelStateDictionary modelState = new();
		modelState.AddModelError("$", "The JSON value could not be converted.");
		modelState.AddModelError(string.Empty, "Start must precede End.");

		Result result = modelState.ToResult();

		Assert.True(result.Errors.TryGetEntry(ValidationResultExtensions.ObjectLevelKey, out ElementEntry entry));
		Assert.Equal(["The JSON value could not be converted.", "Start must precede End."], entry.Values.ToArray());
	}

	[Fact] // review focus 3
	public void ToResult_SeveralErrorsOnAKey_AreKeptInOrder()
	{
		ModelStateDictionary modelState = new();
		modelState.AddModelError("Name", "Name is required.");
		Assert.True(modelState.TryAddModelException("Name", new InvalidOperationException("server detail")));

		Result result = modelState.ToResult();

		Assert.True(result.Errors.TryGetEntry("Name", out ElementEntry entry));
		Assert.Equal(["Name is required.", "The input was not valid."], entry.Values.ToArray());
	}

	[Fact] // review: the object-level key went back as "$", which a view's model-level summary does not show
	public void ToModelStateDictionary_ObjectLevelKey_IsTheModelLevelEntry()
	{
		Result result = Result.Failure().WithError(ValidationResultExtensions.ObjectLevelKey, "Start must precede End.");

		ModelStateDictionary modelState = result.ToModelStateDictionary();

		Assert.True(modelState.TryGetValue(string.Empty, out ModelStateEntry? entry));
		Assert.Equal("Start must precede End.", Assert.Single(entry!.Errors).ErrorMessage);
	}

	[Fact] // review focus 4
	public void ModelLevelErrors_RoundTrip()
	{
		ModelStateDictionary modelState = new();
		modelState.AddModelError(string.Empty, "Start must precede End.");

		ModelStateDictionary roundTripped = modelState.ToResult().ToModelStateDictionary();

		Assert.Equal("Start must precede End.", Assert.Single(roundTripped[string.Empty]!.Errors).ErrorMessage);
	}
```

- [ ] **Step 2: Run them to verify they fail.** Run
  `LIBS="" TESTS="AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj" bash $W/green.sh "FullyQualifiedName~MvcResultExtensionsTests"`.
  Expected: every new test fails (keys `""`, an empty message, and `ElementCollection.With` given the same key twice
  either throws or keeps both entries).
- [ ] **Step 3: Implement.** In `MvcResultExtensions.cs`, replace `ToResult(this ModelStateDictionary …)`:

```csharp
	/// <summary>
	/// Converts the specified model state to a failed result carrying its errors.
	/// </summary>
	/// <remarks>Each key with errors becomes one entry, in the model state's order. MVC's model level (the empty key) and
	/// System.Text.Json's root (<c>$</c>) share <see cref="ValidationResultExtensions.ObjectLevelKey"/>. An error without
	/// a message — a binding exception — gets MVC's own text, never the exception's message.</remarks>
	/// <param name="modelState">The model state. Cannot be null.</param>
	/// <param name="statusCode">The status of the result. The default is 400.</param>
	/// <returns>A failed result with the model state's errors.</returns>
	public static Result ToResult(
		this ModelStateDictionary modelState,
		HttpStatusCode statusCode = HttpStatusCode.BadRequest)
	{
		ArgumentNullException.ThrowIfNull(modelState);

		Dictionary<string, List<string>> errors = new(StringComparer.Ordinal);
		foreach (KeyValuePair<string, ModelStateEntry> pair in modelState)
		{
			if (pair.Value.Errors.Count == 0)
			{
				continue;
			}

			string key = pair.Key.Length == 0 ? ValidationResultExtensions.ObjectLevelKey : pair.Key;
			if (!errors.TryGetValue(key, out List<string>? messages))
			{
				errors[key] = messages = [];
			}

			foreach (ModelError error in pair.Value.Errors)
			{
				messages.Add(string.IsNullOrEmpty(error.ErrorMessage) ? DefaultErrorMessage : error.ErrorMessage);
			}
		}

		return Result
			.Failure()
			.WithStatusCode(statusCode)
			.WithErrors(ElementCollection.With([.. errors.Select(static pair => new ElementEntry(pair.Key, [.. pair.Value]))]));
	}

	/// <summary>The message MVC gives a model error without one (its <c>SerializableError_DefaultError</c>).</summary>
	private const string DefaultErrorMessage = "The input was not valid.";
```

  In `ToModelStateDictionary`:
  - Fill the empty `<param name="result">` with "The result whose errors are copied.".
  - Add `<remarks>`: "The <see cref=\"ValidationResultExtensions.ObjectLevelKey\"/> errors go under the empty key, MVC's
    model level."
  - The loop adds under `entry.Key == ValidationResultExtensions.ObjectLevelKey ? string.Empty : entry.Key`.

  For `ToActionResult`:
  - Replace the comment inside the method with nothing.
  - Set the `<returns>`: "An <see cref=\"ObjectResult\"/> carrying the result and its status: <see cref=\"Microsoft.AspNetCore.Mvc.Filters.ControllerResultFilter\"/>
    (registered by <c>AddXControllerResultMvcOptions()</c>) writes it as its value or as problem details; without the
    filter, the result itself is serialized."

  `ModelError` and `ModelStateEntry` live in `Microsoft.AspNetCore.Mvc.ModelBinding`, which is already imported.
- [ ] **Step 4: Run the tests to verify they pass.** Run the Step 2 command, then the whole project. Expected: all pass
  and 0 warnings; the snapshot is unchanged.
- [ ] **Step 5: Commit.**
  `git commit -m "AspNetCore.Mvc: model-level errors under the object-level key and back, message-less errors get MVC's text"`.

---

### Task 4: Documentation and closing

**Files:** `AspNetCore.Mvc/README.md`, `BREAKING-CHANGES.md`, `MIGRATION.md`, `CHANGELOG.md`, memory
`library-review-program.md`.

- [ ] **Step 1: README.** Rewrite `AspNetCore.Mvc/README.md`'s table and text:
  - `AddXControllerResultMvcOptions()` adds the filters and the `[ApiController]` invalid-model response, and is
    idempotent;
  - every failure, `[ApiController]`'s 400 included, becomes the same problem details (keys by member, `$` for the model
    level);
  - a message-less model error gets "The input was not valid.";
  - `ToResult()` / `ToModelStateDictionary()` map `""` ↔ `$`;
  - `ToActionResult()` needs the filter;
  - content negotiation and endpoint routing are left to the application. Remove the 406 sentence.
- [ ] **Step 2: BREAKING-CHANGES.md.** Add a section "One error format, negotiation left to the application
  (Xpandables.AspNetCore.Mvc)" before the EntityFramework section, with one bullet per change:
  - `RespectBrowserAcceptHeader` / `ReturnHttpNotAcceptable` are no longer set;
  - `[ApiController]`'s invalid-model response is the `Result` problem details (`HttpValidationProblemDetails`, `$` for
    the model level), not MVC's `ValidationProblemDetails`;
  - `ModelState.ToResult()` keys the model level `$` and gives message-less errors the fallback text;
  - `ToModelStateDictionary()` puts `$` under `""`;
  - `AddXControllerResultMvcOptions()` is idempotent.
- [ ] **Step 3: MIGRATION.md.** Add "## Migrating to Xpandables.AspNetCore.Mvc 10.1.0" before the EntityFramework section,
  with a `| Changed | Do instead |` table:
  - relying on 406 → set `options.RespectBrowserAcceptHeader = true; options.ReturnHttpNotAcceptable = true;` in
    `AddControllers(options => …)`;
  - model-level errors read under `""` in a `Result` → read them under `ValidationResultExtensions.ObjectLevelKey` (`$`);
  - MVC's own `[ApiController]` response wanted → `services.Configure<ApiBehaviorOptions>(o => o.InvalidModelStateResponseFactory = …)`
    after `AddXControllerResultMvcOptions()`.
- [ ] **Step 4: CHANGELOG.md.** Add "### Xpandables.AspNetCore.Mvc — review" before "### AotProbe — Data and handler-behavior
  probes", mirroring Steps 2 and 3, the tests and the snapshot.
- [ ] **Step 5: Memory and green.**
  - Add a status line to the memory file.
  - Run `LIBS="AspNetCore.Mvc/AspNetCore.Mvc.csproj AspNetCore.Net/AspNetCore.Net.csproj" TESTS="AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash $W/green.sh`.
    Expected: 0 warnings, all pass.
- [ ] **Step 6: Commit.** `git commit -m "Document the AspNetCore.Mvc review"`.

---

## After the tasks

- Run one final whole-branch review on Opus, read-only. The reviewer must not run git stash, checkout, switch, reset,
  clean, restore, commit or add. Give it this plan's Review Focus and the ledger's `Ruling:` lines.
- Fix every finding test-first, minors included.
- Then present the finishing menu. The owner chooses the merge.
