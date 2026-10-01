# System.Validations review — AOT by generation, one lookup, compiled-once specifications (design)

Date: 2026-10-01. Branch: `review/system-validations`. Owner decisions taken while brainstorming are marked **(owner)**.

## Goal

Xpandables.Validations builds on 10.1.0, flows Xpandables.Generators, and is Native AOT compliant by source generation:
no reflection (neither assembly scanning nor DataAnnotations' `Validator.TryValidateObject`), no
`RequiresUnreferencedCode` / `RequiresDynamicCode`, no `UnconditionalSuppressMessage`, no reflection fallback or feature
switch, no `[Obsolete]`, no `Justification = "<Pending>"`. The validator lookup has one layer instead of three, and a
`Specification<T>` compiles its expression once. The archived work of `archive/10.1.0-wip` on this library is either
already on master (A1: scoped resolution, every validator composed) or excluded (23d170e9's reflection fallback
switches); its `Specification` compile-once change (808dba44) is ported.

## Constraints

- Native AOT by source generation; no reflection fallback; no feature switches; no `[Obsolete]`.
- Breaking changes are free (10.1.0 unreleased) and documented in BREAKING-CHANGES.md, MIGRATION.md, CHANGELOG.md.
- Changes outside System.Validations are allowed where the design needs them: System.Generators (§1), AspNetCore.Net
  (§3), AotProbe and AotProbe.Web (§5), the docs.
- Tests run in the .NET SDK container; every library builds at 0 warnings.
- Every final-review finding is fixed, minors included.

## 1. Generated validators and registration (owner)

A new `ValidatorGenerator` in Xpandables.Generators runs in every assembly that references Xpandables.Validations
(which flows the generator, as Xpandables.Net does). Contracts are matched by metadata name.

### 1.1 Attribute validators (owner: a Xpandables generator, not Microsoft.Extensions.Validation)

For every concrete, non-generic, accessible type declared in the assembly that implements
`System.ComponentModel.DataAnnotations.IRequiresValidation` and carries at least one `ValidationAttribute` (on a
public instance property with a getter, or on the type) or implements `IValidatableObject`, the generator emits an
internal sealed class deriving from the new public `AttributeValidator<T>` (§2). It validates without reflection, with
the semantics of `Validator.TryValidateObject(instance, context, results, validateAllProperties: true)`:

1. Properties (base types' included), in the order the BCL enumerates them through `TypeDescriptor` — the parity
   test of §5 is the authority on that order:
   `[Required]` first; when it fails, the property's other attributes are skipped; otherwise every other attribute of
   the property, each through `attribute.GetValidationResult(value, context)`.
2. Only when step 1 produced no error: the type's attributes, with the instance as value.
3. Only when steps 1–2 produced no error: `IValidatableObject.Validate(context)`.

- The attributes are rebuilt from their syntax at compile time: constructor arguments and named properties/fields
  (`new RangeAttribute(1, 10) { ErrorMessage = "…" }`), including custom `ValidationAttribute` types.
- The `ValidationContext` uses the AOT-safe .NET 10 constructor `ValidationContext(instance, displayName,
  serviceProvider, items: null)` with `MemberName` set; the display name is `[Display(Name = …)]`, else
  `[DisplayName(…)]`, else the property name (type-level steps: the type name). The service provider is the one the
  validator was built with (attributes may call `GetService`).
- No recursion into nested objects (as today: `TryValidateObject` does not recurse).
- An attribute the generated code cannot rebuild (inaccessible constructor or type, an argument the generator cannot
  write as C#) is an error diagnostic: there is no reflection fallback.

### 1.2 `AddX{Assembly}Validators()`

Per assembly (the name as for `AddX{Assembly}Handlers`), in `Microsoft.Extensions.DependencyInjection`, a generated
`AddX{Assembly}Validators(this IServiceCollection)` registers, closed and with `TryAddEnumerable` (idempotent):

- every concrete, non-generic, accessible class of the assembly implementing `IValidator<T>` (transient);
- the generated attribute validator of every type of §1.1 (transient);
- for every validated type (from either list): its `IValidatorResolver` (`ValidatorResolver<T>`, singleton) and its
  `ICompositeValidator<T>` (scoped, built by the §2 rule);
- the default `IValidatorProvider` (TryAdd).

It is emitted when the assembly has something to register (always in an executable, empty there otherwise, as the
service entry points). `AddXValidator<T, TValidator>()` stays for manual registration.

### 1.3 Diagnostics (`XVA…`, release-tracked)

| ID | Severity | Meaning |
|---|---|---|
| `XVA001` | Warning | A validator class or an `IRequiresValidation` type with rules is not accessible from the generated code (private nested, file-local); it is not registered. |
| `XVA002` | Warning | A validator class or a validated type is generic (open); it is not registered — register its closed forms with `AddXValidator<T, TValidator>()`. |
| `XVA003` | Error | An attribute cannot be rebuilt by the generated code (inaccessible constructor or type, an argument that cannot be written as C#). |

### 1.4 Removed

- `DefaultValidator<T>` (`Validator.TryValidateObject` and its IL2026 suppression).
- `AddXValidators(params IEnumerable<Assembly>)` (assembly scanning, `MakeGenericType`, `Requires*`).
- `AddXCompositeValidator()` (open-generic registration): the generated registration registers closed composites.

## 2. Contracts and resolution (owner: provider and factory merged)

- `IValidatorFactory`, `ValidatorFactory` and the three `AddXValidatorFactory(…)` overloads are removed.
- `IValidatorProvider` keeps `TryGetValidator(Type)` and `TryGetValidator<T>()`; `ValidatorProvider` does the lookup
  itself, scoped (validators resolved from the request scope), through a type → `IValidatorResolver` frozen
  dictionary built once by an internal singleton from the registered resolvers (was a linear scan per call). A type not
  implementing `IRequiresValidation` still throws `ArgumentException`.
- One composition rule, shared by both lookups and by `ICompositeValidator<T>`: every registered validator runs,
  composed in a `CompositeValidator<T>` when there are several; the generated attribute validator (an
  `AttributeValidator<T>`) is dropped when a specific validator exists **(owner: the custom validator replaces the
  attributes)**; none → `null` (the provider) or `InvalidOperationException` naming the registration (the composite).
- New public `abstract class AttributeValidator<T> : Validator<T>` (constructor takes `IServiceProvider`), the base of
  the generated validators and the marker of that rule.
- `Validator<T>` loses its protected `ServiceProvider` property and `(IServiceProvider)` constructor: derived
  validators use constructor injection.
- `IValidatorResolver`, `ValidatorResolver<T>`, `IValidator`, `IValidator<T>`, `ICompositeValidator<T>`,
  `CompositeValidator<T>` keep their shape; `IValidatorResolver`'s CA1033 suppression gets its justification.
- The extensions class `IValiadatorExtensions` (file `IValiadatorExtensions.cs`) becomes
  `ValidatorServiceCollectionExtensions`.
- DI: `AddXValidatorProvider()` is TryAdd (scoped; it replaced); `AddXValidatorProvider<T>()` and
  `AddXValidatorProvider(instance)` replace; `AddXValidator<T, TValidator>()` also adds the default provider (TryAdd).

## 3. Consumers

- AspNetCore.Net: `AddXResultEndpointValidator()` no longer registers a factory; the validation behaviors' composite
  (`AddXValidationBehavior…`) uses the §2 rule; its README and MIGRATION replace
  `AddXValidator<T, DefaultValidator<T>>()` with the generated `AddX{Assembly}Validators()`.
- AotProbe: the `validations` stage registers through the generated method and validates an attribute-only type.
- AotProbe.Web: `AddXAotProbeWebValidators()` replaces the manual `AddXValidator` calls; an attribute-only type is
  validated on an endpoint (400 problem details).

## 4. `Specification<T>` and miscellany

- The predicate is compiled once and cached (808dba44); `IsSatisfiedBy`, the `Func` conversion and the `IEnumerable`
  extensions (`Where`, `Any`, `All`, `First`, `FirstOrDefault`, `Single`, `SingleOrDefault`, `Count`) use it; another
  `ISpecification<T>` implementation is compiled per call, as today.
- A specification built from a `Func<T, bool>` keeps that delegate as its predicate (no compilation).
- `Equals` / `GetHashCode` are defined on the expression (the record's generated equality compared the `Lazy`
  wrapper, and a cached delegate would have joined the comparison); the `Lazy<Expression>` wrapper goes (the
  expression was always computed eagerly).
- The composite constructors throw `ArgumentNullException` for a null operand (was `NullReferenceException`); the
  `[Required]` attributes on parameters (no effect) and the `<Pending>` CA1062 suppressions go; CA1720 on `Single`
  gets its justification.
- Version 10.0.15 → 10.1.0; Xpandables.Validations references and flows Xpandables.Generators (analyzer reference,
  package dependency written).

## 5. Tests

- Generator parity: for a corpus of models (`[Required]`, `[Range]`, `[StringLength]`, `[RegularExpression]`,
  `[EmailAddress]`, `[Compare]`, a custom `ValidationAttribute`, type-level attributes, `IValidatableObject`,
  `[Display(Name)]`, `[DisplayName]`, inherited properties, null and empty values), the generated validator's results
  equal `Validator.TryValidateObject`'s (messages, member names, order, short-circuits). The test may use reflection;
  the library may not.
- Generator: every registration, idempotence, the three diagnostics, output that compiles in edge cases (nested,
  generic, file-local, name collisions, executable versus library, a type with no rule, attributes with named
  arguments, enums, `typeof`, arrays, `null`).
- Runtime: custom replaces attributes; several validators composed; provider resolves in the request scope
  (`ValidateScopes`); lookup by type and generic lookup agree; `AddXValidatorProvider()` keeps an earlier provider;
  `Specification` compiles once, equality is coherent, null operands throw.
- Guards in System.Validations.Tests: no reflection (`GetTypes(`, `MakeGenericType`, `TryValidateObject`,
  `RequiresUnreferencedCode`, `RequiresDynamicCode`, `UnconditionalSuppressMessage`, `<Pending>`), no `[Obsolete]`
  member, and a public API snapshot (approved file, as Xpandables.Handlers).
- Native AOT: AotProbe and AotProbe.Web publish with 0 IL2xxx/IL3xxx/generator warnings and run successfully,
  including an attribute-only type.

## 6. Documentation and closing

- README of Xpandables.Validations; the validators section and the `XVA` diagnostics in the System.Generators README.
- BREAKING-CHANGES, MIGRATION, CHANGELOG (every removed or renamed member with its replacement; behavior changes:
  `AddXValidatorProvider()` TryAdd, null operands, composition rule).
- AspNetCore.Net README/MIGRATION (§3); memory updated.
- Final whole-branch review (Opus, read-only); every finding fixed, minors included; the owner chooses the merge.

## Out of scope

- Recursive validation of nested objects and collections (`TryValidateObject` does not recurse; unchanged).
- Microsoft.Extensions.Validation integration **(owner)**.
