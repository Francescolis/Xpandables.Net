# System.Validations review Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Xpandables.Validations 10.1.0 is Native AOT compliant by source generation (generated DataAnnotations validators and registration, no reflection), has one lookup layer, composes every validator, and compiles each specification once — with the sound work of `archive/10.1.0-wip` ported.

**Architecture:** A new `ValidatorGenerator` (Xpandables.Generators) emits, per assembly, an attribute validator per validated type (the `Validator.TryValidateObject` semantics, attributes rebuilt at compile time, checked through a small public runtime helper `GeneratedValidation`) and `AddX{Assembly}Validators()`. The library keeps `IValidatorProvider` (scoped, frozen type → resolver map) over `IValidatorResolver`/`CompositeValidator<T>`; the factory layer, the reflective `DefaultValidator<T>` and the assembly scan go.

**Tech Stack:** .NET 10, C# latest, Roslyn incremental generators (netstandard2.0, Microsoft.CodeAnalysis 5.9.0), xUnit 2.9.3, PublicApiGenerator 11.5.4, Docker (`mcr.microsoft.com/dotnet/sdk:10.0`).

**Spec:** `docs/superpowers/specs/2026-10-01-system-validations-review-design.md`

## Global Constraints

- Native AOT by source generation; no reflection fallback; no feature switches; no `[Obsolete]`; no `UnconditionalSuppressMessage`; no `Justification = "<Pending>"`; no `RequiresUnreferencedCode` / `RequiresDynamicCode` in Xpandables.Validations.
- Breaking changes are free (10.1.0 unreleased) and documented in BREAKING-CHANGES.md, MIGRATION.md, CHANGELOG.md.
- Every validator registered for a type runs, the generated attribute validator included; an empty composite throws `InvalidOperationException` (owner, archive 808dba44).
- Tests run in the .NET SDK container (`$W/green.sh`); every library builds at 0 warnings (TreatWarningsAsErrors).
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; nothing is pushed; the owner chooses the merge.
- Every final-review finding is fixed, minors included.

## Review Focus

1. A positional record whose attribute targets the constructor parameter (`record Order([Required] string Name)`): `TryValidateObject` ignores it (the attribute is on the parameter, not the property), so the generated validator must too — no new error appears after migrating. (Task 4 parity test `Parity_AttributeOnRecordParameter_IsIgnoredAsByTheBcl`.)
2. An overriding property that inherits its base's `[Required]` without repeating it: the BCL applies it, so must the generated validator. (Task 4 parity test `Parity_InheritedAttributeOnOverride_IsApplied`.)
3. Attribute arguments of every shape — enum, `typeof`, `params` array, `null`, negative and floating numbers, `char`, named properties: the generated code compiles and validates as the BCL does. (Task 4 parity test `Parity_AttributeArgumentsOfEveryShape` and generator test `Output_Compiles_ForEveryArgumentShape`.)
4. A validated type of a library registered by the library's generated method and, again, manually by the host: no validator runs twice. (Task 5 test `Registration_ByLibraryAndByHand_RunsEachValidatorOnce`.)
5. A `null` instance given to a generated validator or a composite: `ArgumentNullException`, not `NullReferenceException`. (Task 4 test `GeneratedValidator_NullInstance_ThrowsArgumentNullException`, Task 3 test `CompositeValidator_NullInstance_ThrowsArgumentNullException`.)

## Rulings taken while planning

- P1 — The generated attribute validators derive from `Validator<T>` (no `AttributeValidator<T>` base: the composition rule no longer needs a marker); the spec was updated before this plan.
- P2 — `TryGetValidator<T>()` resolves through `new ValidatorResolver<T>()` (no map needed for a closed type); `TryGetValidator(Type)` uses the frozen map. Both apply the same rule (`ValidatorResolver<T>.Resolve`).
- P3 — Generated files use `#nullable disable` for the attribute constructions (`null` arguments of any parameter type compile without CS8625 under warnings-as-errors).
- P4 — An attribute constructor annotated `RequiresUnreferencedCode` (e.g. `RangeAttribute(Type, string, string)`) produces the trim analyzer's own warning in the consumer's generated code: the honest outcome, documented in the README; no suppression.
- P5 — Order of properties and of inherited attributes follows the parity test (spec §1.1); the generator walks the most-derived type first, declaration order within a type, and adds an overridden property's inheritable attributes the derived declaration does not repeat (`AllowMultiple = false`).

---

### Task 0: Workspace

**Files:** `.superpowers/sdd/2026-10-01-system-validations-review/{progress.md,green.sh}` (git-ignored)

- [ ] **Step 1** — `W=.superpowers/sdd/2026-10-01-system-validations-review; mkdir -p $W`; copy the scratchpad `green.sh` into `$W` (it computes its own workspace from its path; `LIBS`, `TESTS` and an optional filter as before). Ledger first line: `# SDD ledger — plan: docs/superpowers/plans/2026-10-01-system-validations-review.md`, then the rulings P1–P5 as `Task 0: Ruling:` lines.
- [ ] **Step 2** — Baseline: `LIBS="System.Validations/System.Validations.csproj System.Generators/System.Generators.csproj AspNetCore.Net/AspNetCore.Net.csproj" TESTS="System.Validations.Tests/System.Validations.Tests.csproj System.Generators.Tests/System.Generators.Tests.csproj AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj" bash $W/green.sh` → Expected: 0 warnings; Validations 126, Generators 227, AspNetCore.Net 162 pass.

---

### Task 1: Package 10.1.0, generator flow, API snapshot and the no-`[Obsolete]` guard

**Files:**
- Modify: `System.Validations/System.Validations.csproj` (version, generator reference)
- Modify: `System.Validations.Tests/System.Validations.Tests.csproj` (PublicApiGenerator, source-dir metadata, generator analyzer)
- Create: `System.Validations.Tests/PublicApiSnapshotTests.cs`, `System.Validations.Tests/PublicApi/Xpandables.Validations.approved.txt`, `System.Validations.Tests/NoObsoleteMemberTests.cs`

**Interfaces:** Produces the approved snapshot every later task updates deliberately (diff = that task's API change).

- [ ] **Step 1: Write the tests.** `PublicApiSnapshotTests.cs` is `System.Handlers.Tests/PublicApiSnapshotTests.cs` with: namespace `System.Validations.Tests`; files `Xpandables.Validations.approved.txt` / `.received.txt`; `Snapshot(typeof(System.ComponentModel.DataAnnotations.IRequiresValidation).Assembly)`; metadata key `ValidationsTestsSourceDir`; message "The public API of Xpandables.Validations differs …". `NoObsoleteMemberTests.cs`:

```csharp
using System.Reflection;

namespace System.Validations.Tests;

/// <summary>Owner rule: no [Obsolete] member — a replaced member is removed and documented.</summary>
public sealed class NoObsoleteMemberTests
{
	[Fact]
	public void XpandablesValidations_DeclaresNoObsoleteMember()
	{
		const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

		string[] obsolete = [.. typeof(System.ComponentModel.DataAnnotations.IRequiresValidation).Assembly.GetTypes()
			.SelectMany(type => type.GetMembers(all).Prepend<MemberInfo>(type))
			// The compiler marks the constructors of a type with required members [Obsolete] for older compilers
			// (with [CompilerFeatureRequired]): not a member the library declares obsolete.
			.Where(member => member.IsDefined(typeof(ObsoleteAttribute), inherit: false)
				&& !member.IsDefined(typeof(System.Runtime.CompilerServices.CompilerFeatureRequiredAttribute), inherit: false))
			.Select(member => $"{member.DeclaringType?.FullName ?? member.Name}.{member.Name}")
			.Distinct()
			.Order()];

		Assert.Empty(obsolete);
	}
}
```

Test csproj additions:

```xml
<PackageReference Include="PublicApiGenerator" Version="11.5.4" />
<ProjectReference Include="..\System.Generators\System.Generators.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
<AssemblyAttribute Include="System.Reflection.AssemblyMetadataAttribute">
  <_Parameter1>ValidationsTestsSourceDir</_Parameter1>
  <_Parameter2>$(MSBuildThisFileDirectory)</_Parameter2>
</AssemblyAttribute>
```

- [ ] **Step 2: Run** `LIBS="" TESTS="System.Validations.Tests/System.Validations.Tests.csproj" bash $W/green.sh "FullyQualifiedName~PublicApi|FullyQualifiedName~NoObsolete"` → Expected: `PublicApi_MatchesTheApprovedSnapshot` FAIL (no approved file; a received file is written), `NoObsoleteMember` PASS.
- [ ] **Step 3: Implement.** `System.Validations.csproj`: `Version`, `AssemblyVersion`, `FileVersion`, `PackageVersion` → `10.1.0` / `10.1.0.0`; add `<ProjectReference Include="..\System.Generators\System.Generators.csproj" OutputItemType="Analyzer" Private="false" PrivateAssets="none" />` (as `System.Net/System.Net.csproj:96`, which writes the package dependency). Review the received snapshot (today's API) and move it to `PublicApi/Xpandables.Validations.approved.txt`.
- [ ] **Step 4: Run** the same command → Expected: PASS; `dotnet pack System.Validations -c Release` (in the container) → the nuspec lists `Xpandables.Generators` 10.1.0.
- [ ] **Step 5: Commit** — `git add System.Validations System.Validations.Tests && git commit -m "Xpandables.Validations 10.1.0 flows Xpandables.Generators; public API snapshot and no-[Obsolete] guard"` (+ trailer).

---

### Task 2: `Specification<T>` compiled once (archive 808dba44)

**Files:**
- Modify: `System.Validations/Specification.cs`, `System.Validations/SpecificationExtensions.cs`
- Test: `System.Validations.Tests/SpecificationCompilationTests.cs` (create)

**Interfaces:** Produces `internal Func<TSource, bool> Specification<TSource>.Predicate`; `SpecificationExtensions` private `ToPredicate<TSource>(this ISpecification<TSource>)`.

- [ ] **Step 1: Write the failing tests**

```csharp
using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;

namespace System.Validations.Tests;

/// <summary>A specification compiles its expression once; equality is the expression's; null operands are rejected.</summary>
public sealed class SpecificationCompilationTests
{
	[Fact]
	public void Specification_IsCompiledOnce()
	{
		Specification<int> positive = new(value => value > 0);

		Func<int, bool> first = positive;
		Func<int, bool> second = positive;

		Assert.Same(first, second);
		Assert.True(positive.IsSatisfiedBy(1));
		Assert.False(positive.IsSatisfiedBy(0));
	}

	[Fact]
	public void Specification_FromAFunc_KeepsTheDelegate()
	{
		Func<int, bool> even = value => value % 2 == 0;
		Specification<int> specification = even;

		Assert.Same(even, (Func<int, bool>)specification);
	}

	[Fact]
	public void EnumerableExtensions_UseTheCompiledPredicate()
	{
		Specification<int> positive = new(value => value > 0);
		int[] values = [-1, 2, 3];

		Assert.Equal([2, 3], values.Where(positive));
		Assert.Equal(2, values.Count(positive));
		Assert.True(values.Any(positive));
		Assert.Same((Func<int, bool>)positive, (Func<int, bool>)positive);
	}

	[Fact]
	public void Equality_IsTheExpressions()
	{
		Expression<Func<int, bool>> expression = value => value > 0;
		Specification<int> a = new(expression);
		Specification<int> b = new(expression);
		_ = a.IsSatisfiedBy(1); // compiles a only: the cache must not take part in equality

		Assert.Equal(a, b);
		Assert.Equal(a.GetHashCode(), b.GetHashCode());
		Assert.NotEqual(a, new Specification<int>(value => value > 0));
	}

	[Fact]
	public void CombiningSpecifications_WithANullOperand_ThrowsArgumentNullException()
	{
		Specification<string> some = new(value => value.Length > 0);

		Assert.Equal("left", Assert.Throws<ArgumentNullException>(() => new Specification<string>((ISpecification<string>)null!, some, ExpressionType.AndAlso)).ParamName);
		Assert.Equal("right", Assert.Throws<ArgumentNullException>(() => new Specification<string>(some, (ISpecification<string>)null!, ExpressionType.AndAlso)).ParamName);
		Assert.Equal("left", Assert.Throws<ArgumentNullException>(() => new Specification<string>((ISpecification<string>)null!, value => true, ExpressionType.AndAlso)).ParamName);
		Assert.Equal("right", Assert.Throws<ArgumentNullException>(() => new Specification<string>(value => true, (Expression<Func<string, bool>>)null!, ExpressionType.AndAlso)).ParamName);
	}
}
```

- [ ] **Step 2: Run** `LIBS="" TESTS="System.Validations.Tests/System.Validations.Tests.csproj" bash $W/green.sh "FullyQualifiedName~SpecificationCompilation"` → Expected: `Specification_IsCompiledOnce`, `Specification_FromAFunc_KeepsTheDelegate`, `EnumerableExtensions_UseTheCompiledPredicate`, `Equality_IsTheExpressions` and the null-operand test FAIL.
- [ ] **Step 3: Implement** in `Specification<TSource>`:
  - replace `private readonly Lazy<Expression<Func<TSource, bool>>> _expression` by `private readonly Expression<Func<TSource, bool>> _expression` (every constructor assigns the expression it computes; `Expression => _expression`);
  - add the cached predicate (from 808dba44):

```csharp
	private Func<TSource, bool>? _predicate;

	/// <summary>The compiled predicate, compiled once per specification.</summary>
	/// <remarks>Evaluating a specification used to compile its expression on every call — under Native AOT, a fresh
	/// interpreted delegate each time. A race compiles it twice at worst; one result is kept.</remarks>
	internal Func<TSource, bool> Predicate =>
		Volatile.Read(ref _predicate)
			?? Interlocked.CompareExchange(ref _predicate, _expression.Compile(), null)
			?? _predicate!;
```

  - a private constructor `Specification(Expression<Func<TSource, bool>> expression, Func<TSource, bool> predicate)` used by `implicit operator Specification<TSource>(Func<TSource, bool> func)` → `new(x => func(x), func)`;
  - `IsSatisfiedBy(source) => Predicate(source)`; `implicit operator Func<TSource, bool>(specification) => specification.Predicate`;
  - the composite constructors: `ArgumentNullException.ThrowIfNull(left); ArgumentNullException.ThrowIfNull(right);` before using them (the `(ISpecification, ISpecification, …)` and `(ISpecification, Expression, …)` overloads validate, then delegate to a private static combiner taking the two expressions); remove the `[Required]` parameter attributes and the `<Pending>` CA1062 suppressions;
  - equality: `public virtual bool Equals(Specification<TSource>? other) => other is not null && EqualityContract == other.EqualityContract && _expression.Equals(other._expression);` and `public override int GetHashCode() => _expression.GetHashCode();` (record members, so the generated equality no longer compares `_predicate`).
  In `SpecificationExtensions`: add `private static Func<TSource, bool> ToPredicate<TSource>(this ISpecification<TSource> specification) => specification is Specification<TSource> known ? known.Predicate : specification.Expression.Compile();` and use it in `Where(IEnumerable)`, `Any`, `All`, `First`, `FirstOrDefault`, `Single`, `SingleOrDefault`, `Count`; the CA1720 suppression on `Single` gets `Justification = "Named after the LINQ operator it mirrors (Enumerable.Single); renaming it would hide the correspondence."`.
- [ ] **Step 4: Run** the full Validations suite → Expected: all pass (the existing `SpecificationTests` / `SpecificationInstanceTests` included).
- [ ] **Step 5: Commit** — `git commit -m "Specification<T> compiles once, keeps a Func's delegate, compares by expression and rejects null operands (archive 808dba44)"`.

---

### Task 3: One lookup layer, every validator composed, no reflection (contracts and DI)

**Files:**
- Delete: `System.Validations/IValidatorFactory.cs`, `System.Validations/ValidatorFactory.cs`, `System.Validations/DefaultValidator.cs`, `System.Validations.Tests/ValidatorFactoryTests.cs`
- Rename: `System.Validations/DependencyInjection/IValiadatorExtensions.cs` → `ValidatorServiceCollectionExtensions.cs` (class `ValidatorServiceCollectionExtensions`)
- Create: `System.Validations/ValidatorResolverMap.cs` (internal), `System.Validations/ValidatorMessages.cs` (internal), `System.Validations/ValidatorProviderExtensions.cs`
- Modify: `ValidatorProvider.cs`, `ValidatorResolver.cs`, `CompositeValidator.cs`, `Validator.cs`, `IValidatorResolver.cs`
- Modify (consumers): `AspNetCore.Net/DependencyInjection/ServiceCollectionExtensions.cs` (`AddXResultEndpointValidator`), `AspNetCore.Net/DependencyInjection/AspNetCoreBehaviorServiceCollectionExtensions.cs`, `AspNetCore.Net/Http/ResultEndpointValidator.cs`; delete `AspNetCore.Net/Http/ValidatorRegistration.cs`; `AotProbe/Program.cs` (`ExerciseValidations`)
- Test: `System.Validations.Tests/ValidationCorrectnessTests.cs`, `ValidatorScopeTests.cs`, `NoReflectionTests.cs` (create); adapt `ValidatorTests.cs`, `ValidatorProviderTests.cs`, `ValidatorResolverTests.cs`, `CompositeValidatorTests.cs`, `ValidatorRegistrationTests.cs`; AspNetCore.Net `BehaviorShapeTests.cs`

**Interfaces:** Produces
- `public static IServiceCollection AddXValidator<TArgument, TValidator>(this IServiceCollection)` (validator transient + `ValidatorResolver<TArgument>` + `AddXCompositeValidator<TArgument>()` + `AddXValidatorProvider()`), all TryAdd/TryAddEnumerable;
- `public static IServiceCollection AddXCompositeValidator<[DAM(AllProperties)] TArgument>(this IServiceCollection) where TArgument : class, IRequiresValidation` (`TryAddScoped<ICompositeValidator<T>, CompositeValidator<T>>`);
- `AddXValidatorProvider()` (TryAddScoped `ValidatorProvider`, TryAddSingleton `ValidatorResolverMap`), `AddXValidatorProvider<T>()` / `(IValidatorProvider)` (Replace);
- `public static IValidator GetRequiredValidator(this IValidatorProvider provider, Type type)` (class `ValidatorProviderExtensions`, namespace `System.ComponentModel.DataAnnotations`) throwing `InvalidOperationException(ValidatorMessages.Missing(type))`;
- `internal static string ValidatorMessages.Missing(Type)` — text: `No validator is registered for '{FullName}', which implements IRequiresValidation: register a validator for it, for example services.AddXValidator<{CSharpName}, {BaseName}Validator>(), or the generated services.AddX{Assembly}Validators().` (C#-style generic names, as AspNetCore.Net's former `ValidatorRegistration`).

- [ ] **Step 1: Write the failing tests** (ported from the archive's `ValidationCorrectnessTests` / `ValidatorScopeTests`, adapted):

```csharp
using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;

namespace System.Validations.Tests;

/// <summary>Every validator runs on both lookups; a type without validator fails loudly; the defaults keep the
/// application's registrations (archive 808dba44, adapted to the generated registration).</summary>
public sealed class ValidationCorrectnessTests
{
	[Fact]
	public async Task Provider_WithTwoValidators_RunsBoth()
	{
		using ServiceProvider provider = Build(services => services
			.AddXValidator<OrderCommand, NameRule>()
			.AddXValidator<OrderCommand, QuantityRule>());
		using IServiceScope scope = provider.CreateScope();

		IValidator validator = Assert.IsAssignableFrom<IValidator>(
			scope.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(OrderCommand)));
		IReadOnlyCollection<ValidationResult> results = await validator.ValidateAsync(new OrderCommand(null, -1));

		Assert.Contains(results, r => r.MemberNames.Contains(nameof(OrderCommand.Name)));
		Assert.Contains(results, r => r.MemberNames.Contains(nameof(OrderCommand.Quantity)));
	}

	[Fact]
	public void GenericLookup_AndLookupByType_Agree()
	{
		using ServiceProvider provider = Build(services => services
			.AddXValidator<OrderCommand, NameRule>()
			.AddXValidator<OrderCommand, QuantityRule>());
		using IServiceScope scope = provider.CreateScope();
		IValidatorProvider validators = scope.ServiceProvider.GetRequiredService<IValidatorProvider>();

		Assert.Equal(2, validators.TryGetValidator<OrderCommand>()!.Validate(new OrderCommand(null, -1)).Count);
		Assert.Equal(2, validators.TryGetValidator(typeof(OrderCommand))!.Validate(new OrderCommand(null, -1)).Count);
	}

	[Fact]
	public async Task CompositeValidator_WithoutAnyValidator_FailsLoudly()
	{
		CompositeValidator<OrderCommand> composite = new([]);

		InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
			() => composite.ValidateAsync(new OrderCommand("a", 1)).AsTask());

		Assert.Contains(nameof(OrderCommand), exception.Message, StringComparison.Ordinal);
		Assert.Contains("AddXValidator<OrderCommand, OrderCommandValidator>()", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void CompositeValidator_NullInstance_ThrowsArgumentNullException()
	{
		CompositeValidator<OrderCommand> composite = new([new NameRule()]);

		Assert.Throws<ArgumentNullException>(() => composite.Validate(null!));
	}

	[Fact]
	public void GetRequiredValidator_WithoutValidator_NamesTheRegistration()
	{
		using ServiceProvider provider = Build(services => services.AddXValidatorProvider());
		using IServiceScope scope = provider.CreateScope();

		InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
			scope.ServiceProvider.GetRequiredService<IValidatorProvider>().GetRequiredValidator(typeof(OrderCommand)));

		Assert.Contains("AddXValidator<OrderCommand, OrderCommandValidator>()", exception.Message, StringComparison.Ordinal);
	}

	[Fact]
	public void DefaultRegistrations_KeepTheApplicationsProvider()
	{
		ServiceCollection services = new();
		services.AddScoped<IValidatorProvider, CustomProvider>();

		services.AddXValidatorProvider().AddXValidator<OrderCommand, NameRule>();

		Assert.Equal(typeof(CustomProvider), Assert.Single(services, d => d.ServiceType == typeof(IValidatorProvider)).ImplementationType);
	}

	[Fact]
	public void ExplicitRegistration_ReplacesTheDefault()
	{
		ServiceCollection services = new();
		services.AddXValidatorProvider();

		services.AddXValidatorProvider<CustomProvider>();

		Assert.Equal(typeof(CustomProvider), Assert.Single(services, d => d.ServiceType == typeof(IValidatorProvider)).ImplementationType);
	}

	private static ServiceProvider Build(Action<IServiceCollection> configure)
	{
		ServiceCollection services = new();
		configure(services);
		return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
	}

	public sealed record OrderCommand(string? Name, int Quantity) : IRequiresValidation;

	private sealed class NameRule : Validator<OrderCommand>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(OrderCommand instance) =>
			string.IsNullOrEmpty(instance.Name) ? [new ValidationResult("Name is required.", [nameof(OrderCommand.Name)])] : [];
	}

	private sealed class QuantityRule : Validator<OrderCommand>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(OrderCommand instance) =>
			instance.Quantity > 0 ? [] : [new ValidationResult("Quantity must be positive.", [nameof(OrderCommand.Quantity)])];
	}

	private sealed class CustomProvider : IValidatorProvider
	{
		public IValidator? TryGetValidator(Type type) => null;

		public IValidator? TryGetValidator<[System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.AllProperties)] TArgument>()
			where TArgument : class, IRequiresValidation => null;
	}
}
```

```csharp
using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;

namespace System.Validations.Tests;

/// <summary>Validators are built and released in the caller's scope; registering twice duplicates nothing
/// (archive 67fc207f).</summary>
public sealed class ValidatorScopeTests
{
	[Fact]
	public void Validator_IsBuiltInTheCallerScope()
	{
		using ServiceProvider root = Build();
		using IServiceScope first = root.CreateScope();
		using IServiceScope second = root.CreateScope();

		var a = (ScopedValidator)first.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(Entity))!;
		var b = (ScopedValidator)second.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(Entity))!;

		Assert.NotSame(a.Dependency, b.Dependency);
	}

	[Fact]
	public void DisposableValidator_IsReleasedWithTheCallerScope()
	{
		using ServiceProvider root = Build();
		ScopedValidator validator;
		using (IServiceScope scope = root.CreateScope())
		{
			validator = (ScopedValidator)scope.ServiceProvider.GetRequiredService<IValidatorProvider>().TryGetValidator(typeof(Entity))!;
		}

		Assert.True(validator.IsDisposed);
	}

	[Fact]
	public void RegisteringTwice_DuplicatesNothing()
	{
		ServiceCollection services = new();
		services.AddScoped<Dependency>();

		services.AddXValidator<Entity, ScopedValidator>().AddXValidator<Entity, ScopedValidator>();

		Assert.Single(services, d => d.ServiceType == typeof(IValidator<Entity>));
		Assert.Single(services, d => d.ServiceType == typeof(IValidatorResolver));
		Assert.Single(services, d => d.ServiceType == typeof(ICompositeValidator<Entity>));
		Assert.Single(services, d => d.ServiceType == typeof(IValidatorProvider));
	}

	private static ServiceProvider Build()
	{
		ServiceCollection services = new();
		services.AddScoped<Dependency>();
		services.AddXValidator<Entity, ScopedValidator>();
		return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
	}

	public sealed record Entity : IRequiresValidation;

	public sealed class Dependency;

	private sealed class ScopedValidator(Dependency dependency) : Validator<Entity>, IDisposable
	{
		public Dependency Dependency => dependency;
		public bool IsDisposed { get; private set; }
		public override IReadOnlyCollection<ValidationResult> Validate(Entity instance) => [];
		public void Dispose() => IsDisposed = true;
	}
}
```

`NoReflectionTests.cs` (same body as `AspNetCore.Net.Tests/NoReflectionTests.cs:26-41`, library folder `System.Validations`), `[InlineData]`: `"GetTypes()"`, `"MakeGenericType"`, `"TryValidateObject"`, `"RequiresUnreferencedCode"`, `"RequiresDynamicCode"`, `"UnconditionalSuppressMessage"`, `"<Pending>"`, `"Assembly.GetCallingAssembly"`, `"[Obsolete"`.

Adapt existing tests: delete `ValidatorFactoryTests.cs`; in `ValidatorTests.cs` delete the four `DefaultValidator_*` tests, `ServiceProvider_CanBeSetViaConstructor`, `ServiceProviderValidator`, `TestServiceProvider`; rewrite `ValidatorProviderTests.cs` on a real container (`services.AddXValidator<TestEntity, TestValidator>()`, scope, `IValidatorProvider`) keeping its six cases (by type with/without validator, non-`IRequiresValidation` → `ArgumentException`, null → `ArgumentNullException`, generic with/without); in `ValidatorResolverTests.cs` delete `Resolve_WithOnlyDefaultValidator_ReturnsDefaultValidator` and `Resolve_WithDefaultAndSpecific_FiltersDefault`; in `CompositeValidatorTests.cs` the three `*_WithEmptyValidators_ReturnsEmpty` become `*_WithEmptyValidators_Throws` (`InvalidOperationException`) and `Validate_ImplementsICompositeValidator` uses one validator; `ValidatorRegistrationTests.cs` drops `.AddXValidatorFactory()` (the provider comes with `AddXValidator`). AspNetCore.Net `BehaviorShapeTests.ValidationBehavior_WithoutAValidator_ThrowsNamingTheRegistration` resolves the behavior (no throw) and asserts the message on `HandleAsync` (`InvalidOperationException` from the empty composite) — ruling: the configuration error surfaces when the request is validated.

- [ ] **Step 2: Run** `LIBS="" TESTS="System.Validations.Tests/System.Validations.Tests.csproj" bash $W/green.sh` → Expected: compile errors (`GetRequiredValidator`, `AddXCompositeValidator<T>` missing) — the tests fail.
- [ ] **Step 3: Implement.**
  - `ValidatorResolver<TArgument>.Resolve`: `ArgumentNullException.ThrowIfNull(serviceProvider); IValidator<TArgument>[] validators = [.. serviceProvider.GetServices<IValidator<TArgument>>()]; return validators.Length switch { 0 => null, 1 => validators[0], _ => new CompositeValidator<TArgument>(validators) };` (no `DefaultValidator` filter).
  - `ValidatorResolverMap` (internal sealed, singleton): constructor `(IEnumerable<IValidatorResolver> resolvers)` builds `FrozenDictionary<Type, IValidatorResolver>` (the last registration of a type wins, `ToFrozenDictionary` over a `Dictionary` filled in order); `public bool TryGet(Type type, [NotNullWhen(true)] out IValidatorResolver? resolver)`.
  - `ValidatorProvider(IServiceProvider services, ValidatorResolverMap map)`: `TryGetValidator(Type type)` → null check, `IRequiresValidation` check (`ArgumentException` as today), `map.TryGet(type, out var r) ? r.Resolve(services) : null`; `TryGetValidator<T>()` → `new ValidatorResolver<T>().Resolve(services)`.
  - `CompositeValidator<TArgument>`: `ThrowIfNoValidator()` at the start of `Validate` and `ValidateAsync` (after `ArgumentNullException.ThrowIfNull(instance)`), throwing `new InvalidOperationException(ValidatorMessages.Missing(typeof(TArgument)))`; materialize `_validators` once in the constructor (`[.. validators.OrderBy(v => v.Order)]`) so neither the check nor the loops re-enumerate.
  - `Validator<TArgument>`: remove `ServiceProvider` and both constructors (the implicit parameterless one remains).
  - `IValidatorResolver<TArgument>`: CA1033 `Justification = "A default interface member deriving the non-generic view from the type argument; implementations never need to override it."`.
  - `ValidatorServiceCollectionExtensions` (renamed): remove `AddXCompositeValidator()`, the three `AddXValidatorFactory*`, `AddXValidators(assemblies)`; `AddXValidatorProvider()` → `services.TryAddSingleton<ValidatorResolverMap>(); services.TryAddScoped<IValidatorProvider, ValidatorProvider>();`; `AddXValidatorProvider<T>()` → `TryAddSingleton<ValidatorResolverMap>()` + `Replace` scoped; add `AddXCompositeValidator<T>()`; `AddXValidator<TArgument, TValidator>()` = `TryAddEnumerable(Transient<IValidator<TArgument>, TValidator>)` + `TryAddEnumerable(Singleton<IValidatorResolver, ValidatorResolver<TArgument>>)` + `AddXCompositeValidator<TArgument>()` + `AddXValidatorProvider()`.
  - `ValidatorMessages.Missing(Type)` and `ValidatorProviderExtensions.GetRequiredValidator` (move the C#-name formatting from `AspNetCore.Net/Http/ValidatorRegistration.cs`).
  - AspNetCore.Net: `AddXResultEndpointValidator()` → `services.TryAddScoped<IResultEndpointValidator, ResultEndpointValidator>(); services.AddXValidatorProvider(); return services.AddXResultHeaderWriter();`; `ResultEndpointValidator` → `IValidator validator = provider.GetRequiredValidator(argument.ParameterType);`; `AspNetCoreBehaviorServiceCollectionExtensions` → each validation registration calls `services.AddXCompositeValidator<TRequest>()` (delete `CompositeValidatorOf` and the `Microsoft.AspNetCore.Http` using); delete `Http/ValidatorRegistration.cs`.
  - AotProbe `ExerciseValidations`: `services.AddXValidator<ProbeOrder, ProbeOrderValidator>()` with a manual `ProbeOrderValidator : Validator<ProbeOrder>` (Task 6 replaces it by the generated registration); keep its assertions on the provider.
  - Snapshot: review the received diff (factory, `DefaultValidator`, `AddXValidators`, `AddXCompositeValidator()`, `Validator.ServiceProvider` removed; `AddXCompositeValidator<T>`, `GetRequiredValidator`, class rename added) and approve it.
- [ ] **Step 4: Run** `LIBS="System.Validations/System.Validations.csproj AspNetCore.Net/AspNetCore.Net.csproj AspNetCore.Mvc/AspNetCore.Mvc.csproj" TESTS="System.Validations.Tests/System.Validations.Tests.csproj AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj" bash $W/green.sh` → Expected: 0 warnings, all pass (the no-reflection guard included).
- [ ] **Step 5: Commit** — `git commit -m "Validations: one lookup layer over a frozen resolver map, every validator composed, an empty composite throws; reflection and the factory removed (archive 808dba44, 67fc207f)"`.

---

### Task 4: Generated attribute validators (`ValidatorGenerator`, part 1)

**Files:**
- Create: `System.Validations/GeneratedValidation.cs` (public static, `[EditorBrowsable(Never)]`)
- Create: `System.Generators/ValidatorGenerator.cs`, `ValidatorGenerator.Model.cs`, `ValidatorGenerator.Parser.cs`, `ValidatorGenerator.Emitter.cs`; modify `System.Generators/AnalyzerReleases.Unshipped.md` (`XVA003 | Usage | Error | Validation attribute cannot be rebuilt by generated code`)
- Modify: `System.Generators.Tests/System.Generators.Tests.csproj` (`<ProjectReference Include="..\System.Validations\System.Validations.csproj" />`)
- Test: `System.Validations.Tests/GeneratedValidatorParityTests.cs`, `System.Generators.Tests/ValidatorGeneratorTests.cs`

**Interfaces:**
- Consumes: `Validator<T>` (Task 3), `IRequiresValidation`.
- Produces: `GeneratedValidation.CreateContext(object instance, string displayName, string? memberName, IServiceProvider? services)`, `GeneratedValidation.Validate(object? value, ValidationContext context, ValidationAttribute[] attributes, ref List<ValidationResult>? errors)`, `GeneratedValidation.ValidateObject(IValidatableObject instance, ValidationContext context, ref List<ValidationResult>? errors)`; generated `internal sealed class {Safe(FullName)}AttributeValidator(global::System.IServiceProvider services) : global::System.ComponentModel.DataAnnotations.Validator<T>` in namespace `System.ComponentModel.DataAnnotations.Generated`, hint name `{Safe(FullName)}.AttributeValidator.g.cs`; model `ValidatedTypeModel` (Task 5 adds the registration from it).

- [ ] **Step 1: Write the runtime helper test and the parity tests.** Models in the test assembly are generated (the test project has the generator as an analyzer since Task 1):

```csharp
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Generated;

namespace System.Validations.Tests;

/// <summary>
/// The generated attribute validators give the results of Validator.TryValidateObject(validateAllProperties: true):
/// same messages, member names, order and short-circuits. The test may use reflection; the library may not.
/// </summary>
public sealed class GeneratedValidatorParityTests
{
	public static TheoryData<object> Instances() =>
	[
		new Customer(),                                                     // [Required] fails: the property's other rules are skipped
		new Customer { Name = "x", Email = "nope", Age = 200, Code = "a" }, // every other rule fails, in declaration order
		new Customer { Name = "Ada Lovelace", Email = "ada@example.org", Age = 36, Code = "AB12" },
		new Window { Width = 2, Height = 1 },                              // properties valid: the type attribute runs
		new Window { Width = 0, Height = 1 },                              // a property fails: the type attribute is skipped
		new Booking { From = new DateOnly(2026, 2, 1), To = new DateOnly(2026, 1, 1) }, // IValidatableObject
		new Booking { From = new DateOnly(2026, 1, 1), To = null },        // [Required] fails: IValidatableObject skipped
		new Derived(),                                                      // inherited and overridden properties
		new Positional(null!),                                              // attribute on the parameter: ignored by the BCL
		new Shapes { Color = (Color)42, Letter = 'z', Ratio = -2.5, Tags = ["a"], Level = "loud" },
		new Shapes { Color = Color.Red, Letter = 'b', Ratio = 0.5, Tags = ["a", "b"], Level = "low" },
	];

	[Theory]
	[MemberData(nameof(Instances))]
	public void GeneratedValidator_GivesTheResultsOfTryValidateObject(object instance)
	{
		List<ValidationResult> expected = [];
		_ = Validator.TryValidateObject(instance, new ValidationContext(instance), expected, validateAllProperties: true);

		IValidator generated = Generated(instance.GetType());
		IReadOnlyCollection<ValidationResult> actual = generated.Validate(instance);

		Assert.Equal(Render(expected), Render(actual));
	}

	[Fact]
	public void Parity_AttributeOnRecordParameter_IsIgnoredAsByTheBcl() =>
		GeneratedValidator_GivesTheResultsOfTryValidateObject(new Positional(null!));

	[Fact]
	public void Parity_InheritedAttributeOnOverride_IsApplied() =>
		Assert.Contains("Label", Render(Generated(typeof(Derived)).Validate(new Derived())), StringComparison.Ordinal);

	[Fact]
	public void Parity_AttributeArgumentsOfEveryShape() =>
		GeneratedValidator_GivesTheResultsOfTryValidateObject(new Shapes { Color = (Color)42, Letter = 'z', Ratio = -2.5, Tags = [], Level = "loud" });

	[Fact]
	public void GeneratedValidator_NullInstance_ThrowsArgumentNullException() =>
		Assert.Throws<ArgumentNullException>(() => Generated(typeof(Customer)).Validate(null!));

	[Fact]
	public void GeneratedValidator_GivesAttributesTheCallerServices()
	{
		ServiceAware.Seen = null;
		IServiceProvider services = new SingleService(new Marker());

		_ = new GeneratedValidatorFactory(services).Create(typeof(Audited)).Validate(new Audited { Value = "x" });

		Assert.IsType<Marker>(ServiceAware.Seen);
	}

	private static IValidator Generated(Type type) => new GeneratedValidatorFactory(new SingleService(null)).Create(type);

	private static string Render(IEnumerable<ValidationResult> results) =>
		string.Join(" | ", results.Select(r => $"{r.ErrorMessage} [{string.Join(",", r.MemberNames)}]"));

	/// <summary>Builds the generated validator of a model of this file (reflection is fine in a test).</summary>
	private sealed class GeneratedValidatorFactory(IServiceProvider services)
	{
		public IValidator Create(Type model)
		{
			string name = model.FullName!.Replace("_", "__", StringComparison.Ordinal).Replace('.', '_').Replace('+', '_') + "AttributeValidator";
			Type validator = typeof(GeneratedValidatorParityTests).Assembly.GetType("System.ComponentModel.DataAnnotations.Generated." + name, throwOnError: true)!;
			return (IValidator)Activator.CreateInstance(validator, services)!;
		}
	}

	private sealed class SingleService(object? service) : IServiceProvider
	{
		public object? GetService(Type serviceType) => service;
	}

	public sealed class Marker;

	public enum Color { Red = 1, Green = 2 }

	public sealed class Customer : IRequiresValidation
	{
		[Required, StringLength(5, MinimumLength = 2), Display(Name = "Full name")]
		public string? Name { get; set; }

		[EmailAddress(ErrorMessage = "Bad e-mail")]
		public string? Email { get; set; }

		[Range(0, 120), DisplayName("Age in years")]
		public int Age { get; set; }

		[RegularExpression("^[A-Z]{2}[0-9]{2}$")]
		public string? Code { get; set; }
	}

	[WiderThanTall]
	public sealed class Window : IRequiresValidation
	{
		[Range(1, int.MaxValue)] public int Width { get; set; }
		[Range(1, int.MaxValue)] public int Height { get; set; }
	}

	public sealed class WiderThanTallAttribute : ValidationAttribute
	{
		public override bool IsValid(object? value) => value is not Window window || window.Width > window.Height;
	}

	public sealed class Booking : IRequiresValidation, IValidatableObject
	{
		[Required] public DateOnly? From { get; set; }
		[Required] public DateOnly? To { get; set; }

		public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
			To < From ? [new ValidationResult($"{validationContext.DisplayName}: To is before From.", [nameof(To)])] : [];
	}

	public class Base : IRequiresValidation
	{
		[Required] public virtual string? Label { get; set; }
		[Range(1, 5)] public int Rank { get; set; }
	}

	public sealed class Derived : Base
	{
		public override string? Label { get; set; }
		[Required] public string? Extra { get; set; }
	}

	// [Required] targets the parameter (ignored by the BCL); [property: Range] targets the property (applied).
	public sealed record Positional([Required] string Name, [property: Range(1, 5)] int Rank = 0) : IRequiresValidation;

	public sealed class Shapes : IRequiresValidation
	{
		[EnumDataType(typeof(Color))] public Color Color { get; set; }
		[AllowedValues('a', 'b')] public char Letter { get; set; }
		[Range(-1.0, 1.0)] public double Ratio { get; set; }
		[Length(2, 3)] public string[] Tags { get; set; } = [];
		[DeniedValues("loud", null)] public string? Level { get; set; }
	}

	public sealed class ServiceAware : ValidationAttribute
	{
		public static object? Seen { get; set; }

		protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
		{
			Seen = validationContext.GetService(typeof(Marker));
			return ValidationResult.Success;
		}
	}

	public sealed class Audited : IRequiresValidation
	{
		[ServiceAware] public string? Value { get; set; }
	}
}
```

Generator tests (`System.Generators.Tests/ValidatorGeneratorTests.cs`): harness as `HandlerSourceGeneratorTests` (`Run(source, assemblyName, params MetadataReference[])`, references = `GetReferences()` of that file plus `typeof(System.ComponentModel.DataAnnotations.IRequiresValidation).Assembly` and `typeof(System.ComponentModel.DataAnnotations.ValidationAttribute).Assembly`; `GeneratorRun` with `Output` (all generated trees joined), `Errors`, `Diagnostics`). Cases:
- `TypeWithAttributes_GetsAValidatorThatCompiles` — `public sealed class Order : IRequiresValidation { [Required] public string? Name { get; set; } }` → output contains `internal sealed class App_OrderAttributeValidator(global::System.IServiceProvider services) : global::System.ComponentModel.DataAnnotations.Validator<global::App.Order>`, no errors.
- `Output_Compiles_ForEveryArgumentShape` — the `Shapes` and `Customer` models above in source (namespace `App`), plus `[Range(typeof(decimal), "0.1", "9.9")]` and a custom attribute with a named property of enum type → no error (warnings: only IL2026 from the analyzer is not produced by the compilation in the test, so `Errors` empty).
- `TypeWithoutRules_GetsNothing` — `IRequiresValidation` without attributes and not `IValidatableObject` → no `AttributeValidator` in output.
- `IValidatableObjectOnly_GetsAValidator`.
- `GenericOrAbstractType_GetsNoAttributeValidator` (XVA002 belongs to Task 5; here: no validator emitted).
- `AttributeWithInaccessibleConstructor_ReportsXVA003` — `public sealed class Odd : ValidationAttribute { internal Odd() { } }` declared in a referenced compilation (so `internal` is not accessible), used on a property → one `XVA003` error naming `Odd`, no validator emitted for the type.
- `ContractsAssembly_GetsNothing` — run on a compilation that declares `IRequiresValidation` itself → no output.

- [ ] **Step 2: Run** `LIBS="" TESTS="System.Validations.Tests/System.Validations.Tests.csproj System.Generators.Tests/System.Generators.Tests.csproj" bash $W/green.sh "FullyQualifiedName~Parity|FullyQualifiedName~GeneratedValidator|FullyQualifiedName~ValidatorGenerator"` → Expected: FAIL (no generated type: `TypeLoadException`; generator missing).
- [ ] **Step 3: Implement `GeneratedValidation`** (System.Validations, namespace `System.ComponentModel.DataAnnotations`):

```csharp
/// <summary>The steps of <see cref="Validator.TryValidateObject(object, ValidationContext, ICollection{ValidationResult}?, bool)"/>
/// that the generated attribute validators call, without reflection. Not meant to be called directly.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class GeneratedValidation
{
	/// <summary>A context built with the Native AOT safe constructor (the display name is known at compile time).</summary>
	public static ValidationContext CreateContext(object instance, string displayName, string? memberName, IServiceProvider? services) =>
		new(instance, displayName, services, items: null) { MemberName = memberName };

	/// <summary>Validates a value against its attributes: the first <see cref="RequiredAttribute"/> first and, when it
	/// fails, nothing else; then every other attribute.</summary>
	public static void Validate(object? value, ValidationContext context, ValidationAttribute[] attributes, ref List<ValidationResult>? errors)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(attributes);

		RequiredAttribute? required = null;
		foreach (ValidationAttribute attribute in attributes)
		{
			if (attribute is RequiredAttribute found)
			{
				required = found;
				break;
			}
		}

		if (required?.GetValidationResult(value, context) is { } missing)
		{
			(errors ??= []).Add(missing);
			return;
		}

		foreach (ValidationAttribute attribute in attributes)
		{
			if (!ReferenceEquals(attribute, required) && attribute.GetValidationResult(value, context) is { } failure)
			{
				(errors ??= []).Add(failure);
			}
		}
	}

	/// <summary>Adds the failures of <see cref="IValidatableObject.Validate(ValidationContext)"/>.</summary>
	public static void ValidateObject(IValidatableObject instance, ValidationContext context, ref List<ValidationResult>? errors)
	{
		ArgumentNullException.ThrowIfNull(instance);

		foreach (ValidationResult? result in instance.Validate(context) ?? [])
		{
			if (result != ValidationResult.Success)
			{
				(errors ??= []).Add(result!);
			}
		}
	}
}
```

- [ ] **Step 4: Implement the generator.** `ValidatorGenerator.cs`:

```csharp
namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// Generates, for every type of an assembly that implements <c>IRequiresValidation</c> and declares DataAnnotations
/// rules, a validator with the semantics of <c>Validator.TryValidateObject(…, validateAllProperties: true)</c> and no
/// reflection, and (Task 5) <c>AddX{Assembly}Validators()</c>.
/// </summary>
[Generator]
public sealed partial class ValidatorGenerator : IIncrementalGenerator
{
	internal const string TypesStep = "ValidatorTypes";

	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		IncrementalValuesProvider<TypeModel> types = context.SyntaxProvider
			.CreateSyntaxProvider(
				static (node, _) => node is ClassDeclarationSyntax { BaseList: not null }
					or RecordDeclarationSyntax { BaseList: not null } and not RecordDeclarationSyntax { ClassOrStructKeyword.RawKind: (int)SyntaxKind.StructKeyword },
				static (syntax, cancellationToken) => Parser.Parse(syntax, cancellationToken))
			.Where(static model => model is not null)
			.Select(static (model, _) => model!)
			.WithTrackingName(TypesStep);

		context.RegisterSourceOutput(types, static (sourceContext, type) => Emitter.EmitValidator(sourceContext, type));
	}
}
```

`ValidatorGenerator.Model.cs`:

```csharp
public sealed partial class ValidatorGenerator
{
	/// <param name="Name">The property name.</param>
	/// <param name="DisplayName">The C# expression of the display name (a literal, or a display attribute's <c>GetName()</c>).</param>
	/// <param name="Attributes">The C# expressions that build the property's validation attributes.</param>
	private sealed record PropertyModel(string Name, string DisplayName, EquatableArray<string> Attributes);

	/// <param name="FullName">The fully qualified type name (<c>global::…</c>).</param>
	/// <param name="ClassName">The generated validator's class name.</param>
	private sealed record ValidatedTypeModel(
		string FullName,
		string ClassName,
		string DisplayName,
		EquatableArray<PropertyModel> Properties,
		EquatableArray<string> TypeAttributes,
		bool IsValidatableObject);

	/// <param name="Argument">The validated type of a validator class (<c>IValidator&lt;T&gt;</c>).</param>
	/// <param name="Implementation">The validator class.</param>
	private sealed record ValidatorClassModel(string Argument, string Implementation);

	/// <summary>One declaration: the validated type it is (if it has rules), the validator classes it is, its diagnostics.</summary>
	private sealed record TypeModel(
		ValidatedTypeModel? Validated,
		EquatableArray<ValidatorClassModel> Validators,
		EquatableArray<DiagnosticInfo> Diagnostics);
}
```

`ValidatorGenerator.Parser.cs` — `Parse(GeneratorSyntaxContext, CancellationToken)`:
1. Contracts `System.ComponentModel.DataAnnotations.IRequiresValidation`, `…IValidator\`1`, `…ValidationAttribute`, `…RequiredAttribute`, `…IValidatableObject`, `…DisplayAttribute`, `System.ComponentModel.DisplayNameAttribute` by metadata name; none, or `IRequiresValidation` declared in this compilation → `null`.
2. Declared symbol `INamedTypeSymbol { TypeKind: Class }`; a partial type is parsed once (the first declaration the syntax filter passes, as `HandlerSourceGenerator.Parser`).
3. Validated type (Task 4 part): implements `IRequiresValidation`, `!IsAbstract`, `!IsStatic`, no type parameters in it or a container, accessible (`!Reachability.IsFileLocal(type) && compilation.IsSymbolAccessibleWithin(type, compilation.Assembly)`).
   - Properties: walk `type`, then `type.BaseType`, … to `object`; per type, its members in declaration order: `IPropertySymbol { IsStatic: false, IsIndexer: false, DeclaredAccessibility: Accessibility.Public, GetMethod.DeclaredAccessibility: Accessibility.Public }`, each name once (the first seen, i.e. the most derived). Its attributes: `property.GetAttributes()` whose class derives from `ValidationAttribute`, then those of `property.OverriddenProperty`, … whose attribute class is inheritable (`AttributeUsage.Inherited`, default true) and, when `AllowMultiple` is false, not already present (P5).
   - Display name: the most-derived `DisplayAttribute` → `s_display_{Name}.GetName() ?? "{Name}"` (a static field holding the rebuilt attribute); else `DisplayNameAttribute` → `s_display_{Name}.DisplayName`; else the literal `"{Name}"`. Type context: the same over the type's attributes, else `"{type.Name}"`.
   - Type attributes: `type.GetAttributes()` deriving from `ValidationAttribute`, then the base types' inheritable ones (same de-duplication).
   - `IsValidatableObject`: `type.AllInterfaces` contains `IValidatableObject`.
   - No property attribute, no type attribute, not `IValidatableObject` → `Validated = null`.
   - Every attribute is rendered by `TryRender(AttributeData, Compilation, out string expression)`: `new {class}({args}) { {named} }`; the class and its constructor must be accessible (`IsSymbolAccessibleWithin`), a named argument must be a public settable property or field; each `TypedConstant` by `Render`:

```csharp
private static string? Render(TypedConstant constant, Compilation compilation)
{
	if (constant.Kind == TypedConstantKind.Error)
	{
		return null;
	}

	if (constant.IsNull)
	{
		return "null";
	}

	switch (constant.Kind)
	{
		case TypedConstantKind.Array:
			string?[] items = [.. constant.Values.Select(item => Render(item, compilation))];
			return items.Any(item => item is null) || constant.Type is not IArrayTypeSymbol array
				? null
				: $"new {array.ElementType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}[] {{ {string.Join(", ", items)} }}";
		case TypedConstantKind.Type:
			return constant.Value is ITypeSymbol type && Reachability.IsReachable(type, compilation)
				? $"typeof({type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})"
				: null;
		case TypedConstantKind.Enum:
			return constant.Type is INamedTypeSymbol enumType && Reachability.IsReachable(enumType, compilation)
				? $"({enumType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})({Literal(constant.Value!)})"
				: null;
		default:
			return Literal(constant.Value!);
	}
}

private static string Literal(object value) =>
	value switch
	{
		string text => SymbolDisplay.FormatLiteral(text, quote: true),
		char character => SymbolDisplay.FormatLiteral(character, quote: true),
		bool flag => flag ? "true" : "false",
		float number => number.ToString("R", CultureInfo.InvariantCulture) + "F",
		double number => number.ToString("R", CultureInfo.InvariantCulture) + "D",
		long number => $"({number.ToString(CultureInfo.InvariantCulture)}L)",
		ulong number => number.ToString(CultureInfo.InvariantCulture) + "UL",
		uint number => number.ToString(CultureInfo.InvariantCulture) + "U",
		IFormattable number => $"(({value.GetType().Name switch { "SByte" => "sbyte", "Byte" => "byte", "Int16" => "short", "UInt16" => "ushort", _ => "int" }})({number.ToString(null, CultureInfo.InvariantCulture)}))",
		_ => value.ToString() ?? "null",
	};
```

   (`double.PositiveInfinity` etc.: `R` gives `∞`; render `double.NaN`/infinities as `global::System.Double.NaN` / `PositiveInfinity` / `NegativeInfinity`, same for `float` — add those three cases before the general ones.) An attribute `TryRender` cannot rebuild → `DiagnosticInfo.Create(UnbuildableAttribute, attribute location ?? type location, attributeClassName, typeName)` and `Validated = null`.
4. `Diagnostics` from step 3; `Validators` stays empty until Task 5.

Descriptor (in `ValidatorGenerator.cs`): `XVA003`, title "Validation attribute cannot be rebuilt by generated code", message `"'{0}' on '{1}' cannot be rebuilt by the generated validator (inaccessible constructor or type, or an argument that cannot be written as C#); '{1}' is not validated by attributes"`, category `Usage`, `Error`.

`ValidatorGenerator.Emitter.cs` — `EmitValidator(SourceProductionContext, TypeModel)`: report `Diagnostics`; for `Validated` emit `{ClassName}.AttributeValidator.g.cs`:

```csharp
// <auto-generated/>
#nullable disable

namespace System.ComponentModel.DataAnnotations.Generated;

/// <summary>Validates <see cref="global::App.Customer"/> as Validator.TryValidateObject(…, validateAllProperties: true) does, without reflection.</summary>
[global::System.CodeDom.Compiler.GeneratedCode("Xpandables.Generators", "10.1.0")]
internal sealed class App_CustomerAttributeValidator(global::System.IServiceProvider services)
	: global::System.ComponentModel.DataAnnotations.Validator<global::App.Customer>
{
	private static readonly global::System.ComponentModel.DataAnnotations.ValidationAttribute[] s_Name =
		[new global::System.ComponentModel.DataAnnotations.RequiredAttribute(), new global::System.ComponentModel.DataAnnotations.StringLengthAttribute(5) { MinimumLength = 2 }];
	private static readonly global::System.ComponentModel.DataAnnotations.DisplayAttribute s_display_Name = new global::System.ComponentModel.DataAnnotations.DisplayAttribute() { Name = "Full name" };
	// … one array per property with attributes, one for the type attributes (s__type), one display field per display attribute

	public override global::System.Collections.Generic.IReadOnlyCollection<global::System.ComponentModel.DataAnnotations.ValidationResult> Validate(global::App.Customer instance)
	{
		global::System.ArgumentNullException.ThrowIfNull(instance);
		global::System.Collections.Generic.List<global::System.ComponentModel.DataAnnotations.ValidationResult> errors = null;

		global::System.ComponentModel.DataAnnotations.GeneratedValidation.Validate(instance.Name,
			global::System.ComponentModel.DataAnnotations.GeneratedValidation.CreateContext(instance, s_display_Name.GetName() ?? "Name", "Name", services),
			s_Name, ref errors);
		// … each property with attributes, in model order

		if (errors is not null)
		{
			return errors;
		}

		// type attributes (when any), with value = instance and the type context (member name null); then return if errors
		// IValidatableObject (when the type implements it):
		// GeneratedValidation.ValidateObject(instance, GeneratedValidation.CreateContext(instance, "<type display>", null, services), ref errors);

		return (global::System.Collections.Generic.IReadOnlyCollection<global::System.ComponentModel.DataAnnotations.ValidationResult>)errors
			?? global::System.Array.Empty<global::System.ComponentModel.DataAnnotations.ValidationResult>();
	}
}
```

`ClassName` = `Identifiers.Safe(fully qualified name without "global::" and with nested `.` kept)` + `"AttributeValidator"` (`App.Customer` → `App_CustomerAttributeValidator`; nested `Outer.Inner` uses the metadata form `Outer+Inner` → `Outer_Inner`; the parity test's factory computes the same name). Field names: `s_{Name}` for a property, `s__type` for the type, `s_display_{Name}` / `s_display__type`.
- [ ] **Step 5: Run** the Step 2 command → Expected: PASS; then the full Validations and Generators suites → all pass. If a parity case differs, the generator is adjusted to the BCL (the parity test is the authority, spec §1.1) and the adjustment ledgered.
- [ ] **Step 6: Commit** — `git commit -m "ValidatorGenerator: DataAnnotations validators generated per validated type, with TryValidateObject's semantics and no reflection (XVA003)"`.

---

### Task 5: `AddX{Assembly}Validators()` (`ValidatorGenerator`, part 2)

**Files:** Modify `System.Generators/ValidatorGenerator*.cs`, `AnalyzerReleases.Unshipped.md` (`XVA001 | Usage | Warning | Validator or validated type not accessible from generated code`, `XVA002 | Usage | Warning | Generic validator or validated type`); Test `System.Generators.Tests/ValidatorGeneratorTests.cs`, `System.Validations.Tests/GeneratedRegistrationTests.cs`

**Interfaces:**
- Consumes: `TypeModel` (Task 4), `ValidatorServiceCollectionExtensions.AddXValidator<TArgument, TValidator>()` (Task 3).
- Produces: `public static class {Asm}ValidatorRegistrations` (namespace `Microsoft.Extensions.DependencyInjection`, `Asm = Identifiers.Assembly(assemblyName)`) with `public static IServiceCollection AddX{Asm}Validators(this IServiceCollection services)`; hint `{Asm}.ValidatorRegistrations.g.cs`.

- [ ] **Step 1: Write the failing tests.** Generator: `Registration_RegistersEveryValidatorAndAttributeValidator` (a validator class `OrderRule : Validator<Order>`, an attribute type `Order`, an attribute-only type `Line` → output contains `AddXValidator<global::App.Order, global::App.OrderRule>(services);`, `AddXValidator<global::App.Order, global::System.ComponentModel.DataAnnotations.Generated.App_OrderAttributeValidator>(services);`, `AddXValidator<global::App.Line, …App_LineAttributeValidator>(services);`, compiles); `PrivateNestedValidator_ReportsXVA001`; `FileLocalValidatedType_ReportsXVA001`; `GenericValidator_ReportsXVA002`; `GenericValidatedTypeWithRules_ReportsXVA002`; `ValidatorWithoutPublicConstructor_ReportsXVA001`; `Executable_GetsAnEmptyMethod_LibraryWithoutValidatorsGetsNothing`; `TwoLibraries_OneConsumer_Compiles` (two libraries each with validators, a consumer calling both methods). Runtime (`GeneratedRegistrationTests`, test assembly name `System.Validations.Tests` → `AddXSystemValidationsTestsValidators`):

```csharp
using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.DependencyInjection;

namespace System.Validations.Tests;

public sealed class GeneratedRegistrationTests
{
	[Fact]
	public void GeneratedRegistration_AttributesAndCustomValidatorBothRun()
	{
		using ServiceProvider provider = new ServiceCollection().AddXSystemValidationsTestsValidators().BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();

		IReadOnlyCollection<ValidationResult> results = scope.ServiceProvider.GetRequiredService<IValidatorProvider>()
			.GetRequiredValidator(typeof(Ticket)).Validate(new Ticket { Seat = null, Row = 0 });

		Assert.Contains(results, r => r.MemberNames.Contains(nameof(Ticket.Seat)));   // [Required], generated
		Assert.Contains(results, r => r.MemberNames.Contains(nameof(Ticket.Row)));    // TicketRule, custom
	}

	[Fact] // Review Focus 4
	public void Registration_ByLibraryAndByHand_RunsEachValidatorOnce()
	{
		using ServiceProvider provider = new ServiceCollection()
			.AddXSystemValidationsTestsValidators()
			.AddXSystemValidationsTestsValidators()
			.AddXValidator<Ticket, TicketRule>()
			.BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();

		IReadOnlyCollection<ValidationResult> results = scope.ServiceProvider.GetRequiredService<ICompositeValidator<Ticket>>()
			.Validate(new Ticket { Seat = null, Row = 0 });

		Assert.Equal(2, results.Count);
	}

	public sealed class Ticket : IRequiresValidation
	{
		[Required] public string? Seat { get; set; }
		public int Row { get; set; }
	}

	public sealed class TicketRule : Validator<Ticket>
	{
		public override IReadOnlyCollection<ValidationResult> Validate(Ticket instance) =>
			instance.Row > 0 ? [] : [new ValidationResult("Row must be positive.", [nameof(Ticket.Row)])];
	}
}
```

- [ ] **Step 2: Run** → Expected: compile error (`AddXSystemValidationsTestsValidators` missing) / generator tests FAIL.
- [ ] **Step 3: Implement.**
  - Parser: validator classes — every `IValidator<T>` in `type.AllInterfaces` (closed `T`, `T` not a type parameter) of a concrete class not implementing `ICompositeValidator\`1`; generic class → `XVA002`; inaccessible, or no public instance constructor → `XVA001` (message names the reason); else `ValidatorClassModel(T, type)`. Validated types that have rules but are generic → `XVA002`; inaccessible (private nested, file-local) → `XVA001` (Task 4 skipped them silently).
  - Descriptors `XVA001` ("'{0}' is not registered: {1}", reasons "it is not accessible from generated code; make it internal or public" / "the container needs a public constructor") and `XVA002` ("'{0}' is generic and is not registered; register its closed forms with services.AddXValidator<T, TValidator>()").
  - Test projects that declare private validators on purpose get `<NoWarn>$(NoWarn);XVA001</NoWarn>` (System.Validations.Tests, AspNetCore.Net.Tests, and any other test project whose build reports XVA001 — ledger each); a library or an application never does.
  - Pipeline: `types.Collect().Combine(compilation.Select(assembly name, OutputKind is ConsoleApplication or WindowsApplication))` → `Emitter.EmitRegistration`: one `AddXValidator<{Argument}, {Implementation}>(services)` per validator class and per validated type (`{FullName}`, `global::System.ComponentModel.DataAnnotations.Generated.{ClassName}`), sorted ordinally; nothing to register and not an executable → no file.

```csharp
// <auto-generated/>
#nullable enable

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers the validators of the assembly, and the generated attribute validators, with closed types.</summary>
[global::System.CodeDom.Compiler.GeneratedCode("Xpandables.Generators", "10.1.0")]
public static class AppValidatorRegistrations
{
	/// <summary>Registers every validator of the assembly (TryAddEnumerable: calling it twice registers nothing more).</summary>
	public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddXAppValidators(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services)
	{
		global::System.ArgumentNullException.ThrowIfNull(services);

		global::Microsoft.Extensions.DependencyInjection.ValidatorServiceCollectionExtensions.AddXValidator<global::App.Order, global::App.OrderRule>(services);
		global::Microsoft.Extensions.DependencyInjection.ValidatorServiceCollectionExtensions.AddXValidator<global::App.Order, global::System.ComponentModel.DataAnnotations.Generated.App_OrderAttributeValidator>(services);
		return services;
	}
}
```

- [ ] **Step 4: Run** `LIBS="System.Generators/System.Generators.csproj System.Validations/System.Validations.csproj AspNetCore.Net/AspNetCore.Net.csproj" TESTS="System.Generators.Tests/System.Generators.Tests.csproj System.Validations.Tests/System.Validations.Tests.csproj System.Handlers.Tests/System.Handlers.Tests.csproj AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj" bash $W/green.sh` → Expected: 0 warnings, all pass.
- [ ] **Step 5: Commit** — `git commit -m "ValidatorGenerator: AddX{Assembly}Validators registers the assembly's validators and attribute validators (XVA001, XVA002)"`.

---

### Task 6: Consumers and the Native AOT gate

**Files:** `AotProbe/Program.cs`, `AotProbe.Web/Program.cs`; AspNetCore.Net tests if they referenced removed members.

- [ ] **Step 1: Probe changes (the probes are the tests).** AotProbe `ExerciseValidations`: `services.AddXAotProbeValidators()` (delete the manual `ProbeOrderValidator`); `ProbeOrder` is attribute-only (`[Required] public string? Name { get; init; }`, `[Range(1, 10)] public int Quantity { get; init; }`); `Require(validator.Validate(new ProbeOrder()).Count == 2, "generated attribute validator")` and `== 0` for a valid order. AotProbe.Web: `.AddXAotProbeWebValidators()` replaces the three `AddXValidator` calls; add `internal sealed record Signup : IRequiresValidation { [Required, EmailAddress] public string? Email { get; init; } }`, `[JsonSerializable(typeof(Signup))]` and `[JsonSerializable(typeof(Result<Signup>))]` in `ProbeJsonContext`, route `app.MapPost("/signups", (Signup signup) => Result.Created(signup)).WithXValidationSupport().WithXResultSupport();`, checks `POST /signups {"email":"nope"}` → 400 `application/problem+json`, `{"email":"ada@example.org"}` → 201.
- [ ] **Step 2: Run** `bash $W/aotprobe.sh` and `bash $W/aotprobeweb.sh` (recreate both from the A1 versions: linux-x64 publish in the SDK container with clang, log to `$W`, run) → Expected: `publish rc=0`, 0 `IL2xxx/IL3xxx/X…` warnings in both logs, `AOT probe: all exercises completed.`, `AotProbe.Web: all checks passed`, `run rc=0`. A warning from an Xpandables library is a finding: fix it test-first in the owning code and ledger it.
- [ ] **Step 3: Commit** — `git commit -m "AOT probes validate through the generated registration, including attribute-only types"`.

---

### Task 7: Documentation and closing

- [ ] **Step 1** — `System.Validations/README.md`: rewrite from the archive's README (808dba44) adapted: generated validators (`AddX{Assembly}Validators()`, attribute validators, the TryValidateObject semantics, no recursion, attribute constructors annotated `RequiresUnreferencedCode` warn in your own build — P4), `AddXValidator<T, TValidator>()`, composition (every validator runs; none → `InvalidOperationException`), `IValidatorProvider` / `GetRequiredValidator`, `Specification` (compiled once, `Where(spec)`, `Func` conversion), the `XVA` diagnostics.
- [ ] **Step 2** — `System.Generators/README.md`: a "Validators (Xpandables.Validations)" section and the `XVA001`–`XVA003` rows.
- [ ] **Step 3** — BREAKING-CHANGES (section "One lookup, generated validators, compiled-once specifications (Xpandables.Validations)"), MIGRATION ("Migrating to Xpandables.Validations 10.1.0" table), CHANGELOG ("Xpandables.Validations — System.Validations review"): every removed or renamed member with its replacement (`IValidatorFactory`, `ValidatorFactory`, `AddXValidatorFactory*`, `DefaultValidator<T>`, `AddXValidators(assemblies)`, `AddXCompositeValidator()`, `Validator<T>.ServiceProvider` and its constructor, `IValiadatorExtensions` → `ValidatorServiceCollectionExtensions`), new members (`AddXCompositeValidator<T>()`, `GetRequiredValidator`, `GeneratedValidation`, the generator and `AddX{Assembly}Validators()`), behavior changes (`AddXValidatorProvider()` TryAdd, every validator runs including attributes alongside a custom validator, an empty composite throws, null operands throw, specifications compiled once).
- [ ] **Step 4** — AspNetCore.Net README / MIGRATION / BREAKING (A1 rows mentioning `AddXValidator<T, DefaultValidator<T>>()` → the generated `AddX{Assembly}Validators()`); `docs/superpowers/backlog/2026-10-01-aspnetcore-net-a2.md`: delete the "System.Validations (its own review)" line; memory `library-review-program.md` status line.
- [ ] **Step 5** — Green: `LIBS="System.Generators/System.Generators.csproj System.Validations/System.Validations.csproj System.Handlers/System.Handlers.csproj AspNetCore.Net/AspNetCore.Net.csproj AspNetCore.Mvc/AspNetCore.Mvc.csproj" TESTS="System.Generators.Tests/System.Generators.Tests.csproj System.Validations.Tests/System.Validations.Tests.csproj System.Handlers.Tests/System.Handlers.Tests.csproj AspNetCore.Net.Tests/AspNetCore.Net.Tests.csproj AspNetCore.Mvc.Tests/AspNetCore.Mvc.Tests.csproj" bash $W/green.sh` → Expected: 0 warnings, all pass.
- [ ] **Step 6: Commit** — `git commit -m "Document the System.Validations review"`.

---

## After the tasks

Final whole-branch review (Opus, read-only: no git stash/checkout/switch/reset/clean/restore/commit/add), with this plan's Review Focus and the ledger's `Ruling:` lines; every finding fixed test-first, minors included; then the finishing menu — the owner chooses the merge.
