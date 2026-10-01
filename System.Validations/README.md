# 📦 System.Validations

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Validations.svg)](https://www.nuget.org/packages/Xpandables.Validations)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Validations.svg)](https://www.nuget.org/packages/Xpandables.Validations)

**Validation and specification library extending DataAnnotations: generated attribute validators, composite validators, one lookup, specification combinators — Native AOT by source generation**

[Getting Started](#-getting-started) • [Validators](#%EF%B8%8F-validators) • [Generated validators](#%EF%B8%8F-generated-validators) • [Resolution](#-resolution) • [Specifications](#-specifications) • [DI Registration](#-di-registration)

---

## 📋 Overview

**Xpandables.Validations** extends `System.ComponentModel.DataAnnotations` with a validator hierarchy (`IValidator<T>`, `Validator<T>`, `ICompositeValidator<T>`), validators generated at compile time for your DataAnnotations rules, one lookup (`IValidatorProvider`), and a Specification pattern (`ISpecification<T>`, `Specification<T>`).

It is Native AOT compatible: nothing in it uses reflection. Xpandables.Generators comes with the package and generates, in your project, the attribute validators and `AddX{Assembly}Validators()`.

---

## 🚀 Getting Started

```bash
dotnet add package Xpandables.Validations
```

```csharp
public sealed record CreateUser : IRequiresValidation
{
    [Required, StringLength(50)] public string? Name { get; init; }
    [Required, EmailAddress] public string? Email { get; init; }
}

builder.Services.AddXMyAppValidators(); // generated for the assembly "MyApp"

// In a request scope:
IValidator validator = provider.GetRequiredService<IValidatorProvider>().GetRequiredValidator(typeof(CreateUser));
IReadOnlyCollection<ValidationResult> errors = validator.Validate(new CreateUser { Name = "Ada" });
```

---

## ✔️ Validators

```csharp
public sealed class CreateUserValidator(IUserRepository users) : Validator<CreateUser>
{
    public override int Order => 10; // lower runs first

    public override IReadOnlyCollection<ValidationResult> Validate(CreateUser instance) =>
        users.Exists(instance.Email) ? [new ValidationResult("The e-mail is taken.", [nameof(CreateUser.Email)])] : [];

    // ValidateAsync defaults to Validate; override it for asynchronous rules.
}
```

A validator takes its services in its constructor: it is built by the container, in the caller's scope (a scoped
`DbContext` is fine).

### Composite Validator

`CompositeValidator<T>` runs every validator registered for a type, in `Order`, and merges their results. It is what
`ICompositeValidator<T>` resolves to, and what the provider returns when a type has more than one validator: the
generated attribute validator and your custom validators all run, whichever path (the mediator's `ValidationBehavior`
or the endpoint filter of Xpandables.AspNetCore.Net) validates the request.

```csharp
ICompositeValidator<CreateUser> validator = scope.ServiceProvider.GetRequiredService<ICompositeValidator<CreateUser>>();

// Or built by hand, optionally validating in parallel (only with validators that share no scoped state)
var composite = new CompositeValidator<CreateUser>([new CreateUserValidator(users)], enableParallelValidation: true);
```

A type that implements `IRequiresValidation` and has **no** validator is a configuration error:
`CompositeValidator<T>` and `GetRequiredValidator` throw `InvalidOperationException` naming the registration to add,
instead of letting the request through unvalidated.

`MultipleValidationException`, which carries several `ValidationResult`s (the validation behavior of
Xpandables.AspNetCore.Net throws it), lives in Xpandables.Net.

---

## ⚙️ Generated validators

For every type of your project that implements `IRequiresValidation` and declares DataAnnotations rules — validation
attributes on its public properties or on the type, or `IValidatableObject` — Xpandables.Generators emits a validator
with the semantics of `Validator.TryValidateObject(instance, context, results, validateAllProperties: true)`, without
reflection:

1. the properties (inherited ones included): `[Required]` first and, when it fails, nothing else for that property;
   then every other attribute;
2. only when step 1 found nothing: the type's attributes;
3. only when steps 1–2 found nothing: `IValidatableObject.Validate`.

- The attributes are rebuilt at compile time (constructor and named arguments, your own `ValidationAttribute` types
  included) and the display name comes from `[Display(Name = …)]`, else the property name. Nested objects are not
  validated recursively (as `TryValidateObject`).
- An attribute whose constructor is annotated `RequiresUnreferencedCode` — `[Compare(nameof(Password))]` and
  `[Range(typeof(decimal), "0", "9")]` are the common ones — keeps its trim warning (IL2026) in your trimmed or Native
  AOT build: the generated code calls the constructor as you wrote it, and a warning raised in generated code cannot be
  suppressed at the attribute (use `<NoWarn>` or `.editorconfig`). They still work: `[Compare]` reads the other
  property, which the validator keeps. The same holds for an attribute marked `[Experimental]`; a constructor marked
  `[Obsolete]` (warning form) is not reported again.
- The validator of `T` validates `T`'s rules: given an instance of a derived type through `Validate(T)`, it does not
  validate the derived type's own rules (`TryValidateObject` read the runtime type). The lookup by type
  (`TryGetValidator(instance.GetType())`, as the endpoint filter does) finds the derived type's validator.
- Static properties and properties without a public getter are not validated (as by the BCL).
- The generated validator runs first (`Order` is `int.MinValue`): its errors come before those of your validators.
- A record's positional parameter attribute targets the parameter, not the property, and is ignored (as by the BCL):
  write `[property: Required]`.

`AddX{Assembly}Validators()` (in `Microsoft.Extensions.DependencyInjection`) registers every validator class of the
assembly and every generated attribute validator, with closed types; calling it twice registers nothing more. The
application calls each library's method too: `services.AddXMyLibraryValidators()`.

| Diagnostic | Severity | Meaning |
|------------|----------|---------|
| `XVA001` | Warning | A validator class or a validated type with rules is not accessible from the generated code (private nested, file-local), or a validator has no public constructor; it is not registered. |
| `XVA002` | Warning | A validator class or a validated type with rules is generic; register its closed forms with `AddXValidator<T, TValidator>()`. |
| `XVA003` | Error | An attribute cannot be rebuilt by the generated code (inaccessible constructor or type, an argument that cannot be written as C#). |

---

## 🔍 Resolution

`IValidatorProvider` (scoped) finds the validator of a type: every validator registered for it, composed when there are
several, built in the caller's scope.

```csharp
IValidatorProvider validators = scope.ServiceProvider.GetRequiredService<IValidatorProvider>();

IValidator? byType = validators.TryGetValidator(typeof(CreateUser)); // null when none is registered
IValidator? generic = validators.TryGetValidator<CreateUser>();
IValidator required = validators.GetRequiredValidator(typeof(CreateUser)); // throws when none is registered
```

The lookup by type goes through the registered `IValidatorResolver`s (one `ValidatorResolver<T>` per validated type,
registered by `AddXValidator`), indexed once.

---

## 📋 Specifications

```csharp
Specification<User> named = new(u => u.Name != null);
Specification<User> adult = new(u => u.Age > 17);

// Combine
ISpecification<User> both = Specification.All(named, adult);
ISpecification<User> either = Specification.Any(named, adult);
ISpecification<User> notAdult = Specification.Not(adult);
ISpecification<User> combined = named & adult;   // operators on Specification<T>: &, |, !

// The factory methods return ISpecification<T>: combine those with All, Any, Not (or And, Or, AndAlso, OrElse)
ISpecification<User> grown = Specification.GreaterThan<User, int>(u => u.Age, 17).And(Specification.IsNotNull<User, string>(u => u.Name));

// Evaluate: the predicate is compiled once per specification
bool ok = adult.IsSatisfiedBy(user);
IEnumerable<User> adults = users.Where(adult);
int count = users.Count(adult);
var predicate = (Func<User, bool>)adult;         // explicit

// IQueryable: the expression is translated by the provider
IQueryable<User> query = dbContext.Users.Where(adult);
```

Two specifications are equal when they hold the same expression. A specification built from a `Func<T, bool>` keeps it
as its predicate. Combining with a `null` operand throws `ArgumentNullException`.

### Factory methods

| Method | Description |
|--------|-------------|
| `Equal<T, TValue>(selector, value)` / `NotEqual<T, TValue>(selector, value)` | Property equals / differs from the value |
| `GreaterThan<T, TValue>(selector, value)` / `LessThan<T, TValue>(selector, value)` | Comparison with the value |
| `IsNull<T, TValue>(selector)` / `IsNotNull<T, TValue>(selector)` | Property is / is not null |
| `Contains<T>(selector, value)` / `StartsWith<T>(selector, value)` / `EndsWith<T>(selector, value)` | String tests |
| `True<T>()` / `False<T>()` / `FromExpression<T>(expression)` | Constants and wrapping |

### Combinators

| Method | Operator | Description |
|--------|----------|-------------|
| `Specification.All(specs)` / `And` / `AndAlso` | `&` | Every specification must be satisfied |
| `Specification.Any(specs)` / `Or` / `OrElse` | `\|` | At least one specification must be satisfied |
| `Specification.Not(spec)` | `!` | The specification must not be satisfied |

---

## 🔧 DI Registration

| Method | Description |
|--------|-------------|
| `AddX{Assembly}Validators()` | (generated) Every validator of the assembly and its generated attribute validators |
| `AddXValidator<T, TValidator>()` | One validator, with the resolver, the composite and the default provider (TryAdd: idempotent) |
| `AddXCompositeValidator<T>()` | The `ICompositeValidator<T>` of a type (TryAdd) |
| `AddXValidatorProvider()` | The default `IValidatorProvider` (scoped), unless one is registered |
| `AddXValidatorProvider<T>()` / `AddXValidatorProvider(instance)` | Replaces the provider |

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `System.ComponentModel.DataAnnotations` | `IRequiresValidation`, `IValidator`, `IValidator<T>`, `ICompositeValidator<T>`, `Validator<T>`, `CompositeValidator<T>`, `IValidatorProvider`, `ValidatorProviderExtensions`, `IValidatorResolver`, `IValidatorResolver<T>`, `ValidatorResolver<T>`, `GeneratedValidation` (for the generated code), `ISpecification<T>`, `Specification`, `Specification<T>`, `SpecificationExtensions` |
| `Microsoft.Extensions.DependencyInjection` | `ValidatorServiceCollectionExtensions` |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-systemvalidations)

</div>
