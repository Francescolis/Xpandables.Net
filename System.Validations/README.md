# 📦 System.Validations

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.Validations.svg)](https://www.nuget.org/packages/Xpandables.Validations)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.Validations.svg)](https://www.nuget.org/packages/Xpandables.Validations)

**Validation and specification pattern library extending DataAnnotations with composite validators, specification combinators, and DI integration**

[Features](#-key-features) • [Getting Started](#-getting-started) • [Validators](#-validators) • [Specifications](#-specifications) • [DI Registration](#-di-registration)

---

## 📋 Overview

**Xpandables.Validations** extends `System.ComponentModel.DataAnnotations` with a validator hierarchy (`IValidator<T>`, `ICompositeValidator<T>`, `Validator<T>`), a full Specification pattern implementation (`ISpecification<T>`, `Specification<T>`) with expression-based factory methods and combinator operators, and DI integration for assembly-scanning registration.

---

## 🚀 Getting Started

```bash
dotnet add package Xpandables.Validations
```

---

## ✔️ Validators

```csharp
using System.ComponentModel.DataAnnotations;

// Mark your request as requiring validation
public sealed record CreateUserRequest(string Name, string Email)
    : IRequiresValidation;

// Create a validator
public sealed class CreateUserValidator : Validator<CreateUserRequest>
{
    protected override void Validate(CreateUserRequest instance, ValidationContext context)
    {
        if (string.IsNullOrWhiteSpace(instance.Name))
            context.AddError("Name is required", nameof(instance.Name));

        if (!instance.Email.Contains('@'))
            context.AddError("Invalid email format", nameof(instance.Email));
    }
}

// Use the validator
IValidator<CreateUserRequest> validator = new CreateUserValidator();
var results = new List<ValidationResult>();
bool isValid = validator.TryValidate(request, results);
```

### Composite Validator

`CompositeValidator<T>` runs every validator registered for a type, in `Order`, and merges their results.
It is what `ICompositeValidator<T>` resolves to, and what the provider and the factory return when a type has
more than one validator: the DataAnnotations validator and your custom validators all run, whichever path
(the mediator's `ValidationBehavior` or the endpoint filter) validates the request.

```csharp
// Resolved from the container: all IValidator<CreateUserRequest> registrations
ICompositeValidator<CreateUserRequest> validator = services.GetRequiredService<ICompositeValidator<CreateUserRequest>>();

// Or built by hand, optionally validating in parallel (only with validators that share no scoped state)
var composite = new CompositeValidator<CreateUserRequest>([new CreateUserValidator(), new DefaultValidator<CreateUserRequest>()],
    enableParallelValidation: true);
```

A type that implements `IRequiresValidation` and has **no** validator is a configuration error:
`CompositeValidator<T>` and the endpoint validator throw `InvalidOperationException` instead of letting the
request through unvalidated. In a trimmed or Native AOT application, where assembly scanning is not
available, register the validators explicitly.

### Default Validator

Uses `Validator.TryValidateObject` with DataAnnotations attributes:

```csharp
public sealed class User
{
    [Required]
    public string? Name { get; set; }

    [EmailAddress]
    public string? Email { get; set; }
}

// DefaultValidator automatically validates DataAnnotations attributes
var validator = new DefaultValidator<User>();
```

### MultipleValidationException

Aggregates multiple `ValidationResult` errors into a single exception:

```csharp
throw new MultipleValidationException(
    "Validation failed",
    [
        new ValidationResult("Name is required", ["name"]),
        new ValidationResult("Email is invalid", ["email"])
    ]);
```

---

## 📋 Specifications

```csharp
using System.Linq.Expressions;

// Create specifications using factory methods
var nameSpec = Specification.IsNotNull<User, string>(u => u.Name);
var emailSpec = Specification.Contains<User>(u => u.Email, "@");
var ageSpec = Specification.GreaterThan<User, int>(u => u.Age, 18);

// Combine specifications
var validUser = Specification.All(nameSpec, emailSpec, ageSpec);
var minorOrUnnamed = Specification.Any(
    Specification.LessThan<User, int>(u => u.Age, 18),
    Specification.IsNull<User, string>(u => u.Name));
var notMinor = Specification.Not(Specification.LessThan<User, int>(u => u.Age, 18));

// Operator overloads
var combined = nameSpec & emailSpec & ageSpec;   // AND
var either = nameSpec | ageSpec;                  // OR
var negated = !nameSpec;                          // NOT

// Check
bool isValid = validUser.IsSatisfiedBy(user);

// Use in LINQ queries (the predicate is compiled once per specification)
var query = users.Where(validUser);
Func<User, bool> predicate = validUser;

// Use with IQueryable
var adults = dbContext.Users.Where(ageSpec.Expression);
```

### Factory methods

| Method | Description |
|--------|-------------|
| `Equal<T, TProperty>(expr, value)` | Property equals value |
| `NotEqual<T, TProperty>(expr, value)` | Property not equals value |
| `GreaterThan<T, TProperty>(expr, value)` | Property greater than value |
| `GreaterThanOrEqual<T, TProperty>(expr, value)` | Property >= value |
| `LessThan<T, TProperty>(expr, value)` | Property less than value |
| `LessThanOrEqual<T, TProperty>(expr, value)` | Property <= value |
| `Contains<T>(expr, value)` | String contains |
| `StartsWith<T>(expr, value)` | String starts with |
| `EndsWith<T>(expr, value)` | String ends with |
| `IsNull<T, TProperty>(expr)` | Property is null |
| `IsNotNull<T, TProperty>(expr)` | Property is not null |

### Combinators

| Method | Operator | Description |
|--------|----------|-------------|
| `Specification.All(specs)` | `&` | All specifications must be satisfied |
| `Specification.Any(specs)` | `\|` | At least one specification must be satisfied |
| `Specification.Not(spec)` | `!` | Specification must NOT be satisfied |

---

## 🔧 DI Registration

```csharp
using Microsoft.Extensions.DependencyInjection;

// Register all validators from an assembly (scans for sealed classes implementing IValidator<T>)
builder.Services.AddXValidators(typeof(CreateUserValidator).Assembly);

// Register individual components
builder.Services.AddXValidatorFactory();
builder.Services.AddXValidatorProvider();
builder.Services.AddXCompositeValidator();
builder.Services.AddTransient<IValidator<CreateUserRequest>, CreateUserValidator>();
builder.Services.AddSingleton<IValidatorResolver, ValidatorResolver<CreateUserRequest>>();
```

The parameterless `AddXValidatorFactory()` and `AddXValidatorProvider()` register the defaults only when no
factory or provider is registered yet, so a custom one registered before is kept; the generic overloads
(`AddXValidatorProvider<TProvider>()`) replace the registration. Assembly scanning skips open generic
argument types, and rejects an open generic validator that does not validate its own type parameter.

`AddXValidators` is the complete registration shortcut. It registers the default validator, provider, factory, composite validator, validators discovered in the supplied assemblies, and resolvers for `IRequiresValidation` request types.

```csharp
builder.Services.AddXValidators(typeof(CreateUserValidator).Assembly);
```

For explicit registration, use:

```csharp
builder.Services.AddXCompositeValidator();
builder.Services.AddXValidatorFactory();
builder.Services.AddXValidatorProvider();
```

Assembly scanning uses reflection; explicit registration is preferred for trimmed or Native AOT applications.

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `System.ComponentModel.DataAnnotations` | `IRequiresValidation`, `IValidator`, `IValidator<T>`, `ICompositeValidator<T>`, `Validator<T>`, `DefaultValidator<T>`, `CompositeValidator<T>`, `IValidatorFactory`, `ValidatorFactory`, `IValidatorProvider`, `ValidatorProvider`, `IValidatorResolver`, `IValidatorResolver<T>`, `ValidatorResolver<T>`, `MultipleValidationException`, `ISpecification<T>`, `Specification`, `Specification<T>`, `SpecificationExtensions` |
| `Microsoft.Extensions.DependencyInjection` | `IValiadatorExtensions` |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>
