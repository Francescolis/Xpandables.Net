# System.Data (Xpandables.Data) review, part D3a — generated mapping — design

Date: 2026-09-28 · Branch: `review/system-data-d3a` · Target version: **10.1.0** (Xpandables.Data, still unreleased)

## Goal

Third System.Data sub-review, first half: D1 correctness (merged), D2 infrastructure (merged), **D3a generated mapping
(this spec)**, then D3b (SQL builder architecture).

D3a makes Xpandables.Data AOT-compliant by design. Everything the library learns today by reflecting over entity and
result types is generated at compile time by Xpandables.Generators instead. The library keeps one behavior whether or
not the application is published with Native AOT; publishing with AOT is the application developer's choice.

After D3a:

- System.Data has no `[RequiresUnreferencedCode]` or `[RequiresDynamicCode]` in its public API, and no
  `[DynamicallyAccessedMembers]` except `PublicConstructors` on the implementation types it hands to
  Microsoft.Extensions.DependencyInjection (which requires it); it builds with `IsAotCompatible=true`;
- entity and result types are described by generated metadata (`[DataRecord]`);
- rows are read by generated readers, with column ordinals resolved once per reader;
- repositories can update and delete an entity by its key with optimistic concurrency;
- Xpandables.Data depends on Xpandables.Generators, so an application gets the generation by installing Xpandables.Data.

## Ground rules

- Public NuGet package: no public API removed for lack of in-repo usage; breaking changes allowed and documented in
  `BREAKING-CHANGES.md` `## 10.1.0`, `MIGRATION.md` and `CHANGELOG.md`.
- Other libraries are never edited; their breakages go to `docs/superpowers/pending-adjustments.md`. System.Generators
  is edited: it is where the generation lives.
- Libraries reference System.Generators directly and flow it to their consumers (owner ruling, 2026-09-28; replaces the
  D1/D2 rule "no library project references System.Generators").
- No reflection fallback and no feature switch (owner ruling, 2026-09-28).
- "Green" = System.Data builds in Release with 0 warnings and System.Data.Tests passes; System.Generators(.Tests)
  stay green; the public-API snapshot matches; System.Data.IntegrationTests passes (PostgreSQL, MySQL, SQL Server).
- Builds and tests run in the official .NET SDK container.
- Every behavior change is pinned by a test run RED first.
- Execution: inline, one final whole-branch review on the most capable model.

## Decisions (owner, 2026-09-28)

| # | Question | Decision |
|---|---|---|
| G1 | Reflection fallback for types without generated metadata | None. A type without metadata throws a clear error. No feature switch. |
| G2 | Where the generator lives and how consumers get it | In System.Generators; System.Data references it as an analyzer and the package dependency flows to consumers. |
| G3 | `CompiledDataQueryExtensions` (36 overloads) | Generated inside System.Data at build time. |
| G4 | Entity update and delete | Add `UpdateAsync(entity)` / `DeleteAsync(entity)` with optimistic concurrency. |
| G5 | Assembly scanning (`AddXDataRepositories(lifetime, assemblies)`) | Replaced by a generated registration method. |

## Facts this design rests on

- In .NET 10, `LambdaExpression.Compile()`, `Expression<TDelegate>.Compile()`, `Expression.Lambda<TDelegate>(…)`,
  `Expression.Lambda(Type, …)` and `Expression.Invoke` carry no trimming or AOT attribute. Under Native AOT a compiled
  expression runs through the interpreter. Only `Expression.Lambda(Expression body, …)` without a delegate type is
  `[RequiresDynamicCode]`. A user's selector can therefore still be compiled; only reflection over types has to go.
- A compiler-generated expression tree (`x => new { x.Id, x.Name }`) embeds its `ConstructorInfo` and `MemberInfo`
  by token, so the trimmer keeps them.
- The BCL already has `System.Data.DBConcurrencyException`.

## Section 1 — `[DataRecord]` and generated metadata

**Declaring a record type.**

```csharp
[DataRecord]
[Table("Orders", Schema = "sales")]
public sealed class Order { [Key] public int Id { get; init; } … }

[assembly: DataRecord(typeof(ThirdParty.Customer))]   // a type you do not own
```

- `DataRecordAttribute` (System.Data, public): `AttributeTargets.Class | Struct | Assembly`, `AllowMultiple = true` for
  the assembly form; the constructor with a `Type` is for the assembly form only.
- The type does not have to be `partial`. The generated code uses accessible members only: public (or internal, same
  assembly) constructors, settable and `init` properties, `required` members.
- The generator reads, at compile time: `[Table]` (name, schema), `[Column]` (name, `TypeName`), `[NotMapped]`,
  `[Key]` (else a property named `Id`), `[DatabaseGenerated]` (Identity, Computed), `[Timestamp]`,
  `[ConcurrencyCheck]`, `[Required]`, and the nullable annotations. It picks the constructor at compile time with the
  rules the reflection mapper uses today (the parity tests in Section 7 pin them).
- A mapped property's nullability comes from its annotations: an oblivious reference type (nullable disabled) is
  nullable, `[Required]` makes a column non-nullable. This matches today's `NullabilityInfoContext` results.

**Generated output.** For each record type the generator emits, in the consuming assembly:

- a sealed `DataRecordMetadata<T>` subclass holding the table name, schema and columns, and implementing:
  - `T Read(DbDataReader reader, DataRecordPlan plan)`, the row reader;
  - `object? GetValue(T record, int column)`, a generated `switch`, with no `PropertyInfo`;
  - `void IncrementVersion(T record)`, which increments the `[ConcurrencyCheck]` version columns (Section 4);
- a `[ModuleInitializer]` that registers every metadata of the assembly in `DataRecords`.

**Public API (System.Data).**

```csharp
public abstract class DataRecordMetadata            // non-generic view, for join selectors
{
    public Type RecordType { get; }
    public string Table { get; }
    public string? Schema { get; }
    public IReadOnlyList<DataColumnMetadata> Columns { get; }
    public IReadOnlyList<DataColumnMetadata> Keys { get; }
    public IReadOnlyList<DataConstructorMetadata> Constructors { get; }   // public constructors with parameters
    public bool HasParameterlessConstructor { get; }
    public abstract object ReadObject(DbDataReader reader, DataRecordPlan plan);
    public abstract object? GetValueObject(object record, int column);
}
public abstract class DataRecordMetadata<T> : DataRecordMetadata
{
    public abstract T Read(DbDataReader reader, DataRecordPlan plan);
    public abstract object? GetValue(T record, int column);
    public abstract void IncrementVersion(T record);   // the [ConcurrencyCheck] columns; no-op without one
}
public sealed record DataColumnMetadata(
    string PropertyName, string ColumnName, Type ClrType, string? SqlTypeName, bool IsNullable,
    bool IsKey, DataColumnGeneration Generation, bool IsConcurrencyToken, bool CanWrite);
public sealed record DataConstructorMetadata(
    IReadOnlyList<string> ParameterNames,
    IReadOnlyList<int> ParameterColumns);   // index in Columns of the property named like the parameter, or -1
public enum DataColumnGeneration { None, Identity, Computed, RowVersion }
public static class DataRecords
{
    public static void Register<T>(DataRecordMetadata<T> metadata);
    public static DataRecordMetadata<T> Get<T>();
    public static DataRecordMetadata Get(Type recordType);
    public static bool TryGet(Type recordType, [NotNullWhen(true)] out DataRecordMetadata? metadata);
}
public sealed class DataRecordPlan
{
    public static DataRecordPlan Create(DataRecordMetadata metadata, DbDataReader reader, int start = 0, int end = -1);
    public int Constructor { get; }                 // -1: parameterless; else index in metadata.Constructors
    public ReadOnlySpan<int> ArgumentOrdinals { get; }
    public ReadOnlySpan<int> ColumnOrdinals { get; } // per metadata column; -1 when absent or set by the constructor
}
public static class DataRecordValue { public static T Read<T>(DbDataReader reader, int ordinal); } // the converter generated code calls
```

`DataRecords.Get` of an unregistered type throws `InvalidOperationException`: "'X' is not a data record: mark it
[DataRecord] or add [assembly: DataRecord(typeof(X))]." `DataRecordValue.Read<T>` wraps today's
`DataScalarConverter` (the D1 conversion rules are unchanged).

**Diagnostics** (errors, emitted by the generator):

- `XDR001`: the type has no constructor the reader can use.
- `XDR002`: a mapped property's type is not a supported column type (the scalar set of `DataScalarConverter`).
- `XDR003`: the type is generic, abstract, or not accessible from the assembly that declares the attribute.
- `XDR004`: a `[ConcurrencyCheck]` property is not an `int`/`long` with a setter, or is declared on a struct (the
  repository only holds a copy, so it cannot increment the caller's value) (Section 4).

## Section 2 — Reading rows

- **Per-reader plan.** `DataRecordPlan` holds, for one record type and one result-set shape, the ordinal of each
  column (-1 when the result set does not contain it). It is built once per reader and kept in the reader-scoped cache
  that `DataSqlMapper` already uses (`ConditionalWeakTable<DbDataReader, …>`). A row costs one read and one conversion
  per bound column.
- **Absent columns.** The parameterless constructor is used when there is one; otherwise a constructor with a
  parameter whose column is absent is skipped and the widest constructor whose every parameter has a column is
  called. A property whose column is absent is not assigned. (Corrected in D3c: an earlier wording said the parameter
  received its default.)
- **Scalars.** `MapToScalar` and scalar results are unchanged.
- **`MapToResult<TResult>(reader)`** (raw SQL): a scalar goes through the converter; any other type goes through
  `DataRecords.Get<TResult>()` and throws the G1 error when it is not a record.
- **Server-evaluated projections.** The SQL selects the selector's arguments in order (constructor arguments, then
  member bindings; an entity-typed binding expands to all its columns). The selector is rewritten into
  `Func<DbDataReader, TResult>`: each argument becomes a read of the column at its position through the non-generic
  converter, an entity-typed binding a read of its column range through the entity's metadata, the rest of the selector body (`new { … }`, `new Dto { … }`, arithmetic) is kept. The
  rewritten lambda is built with `Expression.Lambda<TDelegate>` and compiled. Anonymous types and DTOs therefore need
  no `[DataRecord]`.
- **Client-evaluated projections.** The entity is read through its metadata, then the compiled selector runs on it.
  For a selector over joined entities, each parameter is read through `DataRecords.Get(parameter.Type)` over its
  column range (`SqlQueryResult.ProjectionLayout`).
- **Compiled-selector cache.** Compiled selectors (client-evaluated projectors and rewritten server readers) are
  cached process-wide by expression shape. Constants are lifted into an argument array before compiling, so two
  selectors that differ only in constant values share one delegate and never share values. A query rebuilt on every
  call compiles once per shape instead of once per reader. The cache is bounded: it is cleared when it passes 1,024
  shapes, so an application that builds unbounded distinct shapes does not grow without limit.

## Section 3 — SQL builder and repository on metadata

- `DataSqlBuilderBase` reads table names, column bindings, insert columns, identity columns and parameter values from
  `DataRecordMetadata` instead of `PropertyInfo`, attributes and `NullabilityInfoContext`.
- `protected virtual bool IsDatabaseGeneratedIdentity(PropertyInfo property)` becomes
  `protected virtual bool IsDatabaseGeneratedIdentity(DataColumnMetadata column)`.
- `protected virtual IReadOnlyDictionary<string, ColumnBinding> GetColumnBindingsForType(Type entityType)` keeps its
  signature and reads metadata.
- Every `[RequiresUnreferencedCode]` and `[RequiresDynamicCode]`, and every `[DynamicallyAccessedMembers]` except
  `PublicConstructors` on a DI implementation type parameter, is removed from
  `IDataSqlBuilder`, `DataSqlBuilderBase` and the dialects, `IDataSqlMapper`/`DataSqlMapper`,
  `IDataRepository`/`DataRepository`, `IDataUnitOfWork`/`DataUnitOfWork`, `IDataQuery`/`DataQuery`,
  `CompiledDataQuery*`, `DataQuerySource` and the DI extensions.
- Predicate translation is unchanged: closure values are read through the `FieldInfo`/`PropertyInfo` the compiler
  embedded, which is trim-safe.
- `SqlParameterBinder`'s provider-parameter reflection (`SqlDbType`, `TypeName` on the provider's `DbParameter`) is
  out of scope: it reflects over provider types, not user types, and is already justified by D1.

## Section 4 — Entity update and delete with optimistic concurrency

```csharp
Task UpdateAsync(TData entity, CancellationToken cancellationToken = default);
Task DeleteAsync(TData entity, CancellationToken cancellationToken = default);
```

Added to `IDataRepository<TData>` and implemented by `DataRepository<TData>`.

- `UpdateAsync` runs `UPDATE <table> SET <columns> WHERE <keys> [AND <tokens>]`. `<columns>` are the mapped columns
  that are not keys and not generated (Identity, Computed, RowVersion). `DeleteAsync` runs
  `DELETE FROM <table> WHERE <keys> [AND <tokens>]`.
- `<tokens>`: the `[Timestamp]` and `[ConcurrencyCheck]` columns, each compared with the value the entity holds.
  The repository has no change tracking, so the value the entity holds is the one it was loaded with:
  - a `[Timestamp]` row version is written by the database. It is not refreshed on the entity: reload before updating
    the same instance again. Refreshing it (RETURNING/OUTPUT) is deferred to D3b;
  - a `[ConcurrencyCheck]` column is a version number (`int` or `long`; any other type is diagnostic `XDR004`). The
    UPDATE sets it to `column + 1`, and on success the repository increments the entity's value, so the same instance
    can be updated again. The column must have a setter (`init` is not enough; also `XDR004`).
- Zero rows affected throws `DBConcurrencyException` ("The Order with key 42 was modified or deleted by another
  user…"). This covers both a stale token and a missing row.
- A type without a key (no `[Key]`, no `Id` property) throws `InvalidOperationException` before any SQL runs.
- Composite keys (several `[Key]` properties) are supported.
- The statements go through the command interceptor chain and telemetry like every other repository command.

## Section 5 — Generators and packaging

**System.Data.csproj** (`IsAotCompatible` is already `true` for every library through `Directory.Build.props`)

```xml
<ProjectReference Include="..\System.Generators\System.Generators.csproj"
                  OutputItemType="Analyzer" ReferenceOutputAssembly="false" PrivateAssets="none" />
```

`IsAotCompatible` turns on the trim, AOT and single-file analyzers; with `TreatWarningsAsErrors`, any reflection that
comes back fails the build once the annotations that silence it today are removed.

**System.Generators.csproj**: remove `<DevelopmentDependency>true</DevelopmentDependency>`, so the package is a normal
dependency and its analyzer flows to the consumers of Xpandables.Data.

**Flow check (acceptance).** `dotnet pack` System.Generators and System.Data to a local feed, then build a probe that
has only `<PackageReference Include="Xpandables.Data" />`:

- the Xpandables.Data `.nuspec` lists Xpandables.Generators with no `exclude` of `Analyzers`;
- the probe's `[DataRecord]` type gets generated metadata;
- the probe publishes with `PublishAot=true` with 0 trim/AOT warnings and runs a query, an insert, an update with a
  concurrency conflict and a projection to an anonymous type.

Project references do not flow analyzers transitively, so the repo's test projects keep their own analyzer reference
to System.Generators.

**Generators** (System.Generators, all gated, Parser/Model/Emitter, models built on `EquatableArray`):

- `DataRecordGenerator` (new): `ForAttributeWithMetadataName("System.Data.DataRecordAttribute")` for types and for
  the assembly form. Emits Section 1's output and diagnostics.
- `DataQueryArgsGenerator`: rebuilt to the same Parser/Model/Emitter standard with `EquatableArray` models. Its output
  is unchanged (its existing tests pin it).
- Compiled-query overloads: a generator gated on an internal marker attribute declared in System.Data
  (`[GenerateCompiledQueryOverloads]` on `partial static class CompiledDataQueryExtensions`) emits the 36 overloads
  (4 operations × 9 arities). A consumer never has the marker, so it never gets them. The hand-written file is
  deleted.
- Repository registrations: `ServiceRegistrationGenerator` gains a discovery for non-abstract, sealed classes
  implementing `IDataRepository` declared in the compilation and, when there is at least one, emits
  `internal static IServiceCollection AddXDataRepositoriesGenerated(this IServiceCollection, ServiceLifetime lifetime =
  ServiceLifetime.Scoped)` (the repo's `AddX…Generated` convention, like `AddXServicesGenerated`), registering each class under each of its repository interfaces with `TryAdd`, as the scanning method did.
  `AddXDataRepositories(ServiceLifetime, params IEnumerable<Assembly>)` is removed.

## Section 6 — Documentation and other libraries

- `System.Data/README.md`: `[DataRecord]` first; no "add Xpandables.Generators yourself" instruction; update/delete by
  entity; the generated repository registration.
- `BREAKING-CHANGES.md`, `MIGRATION.md`, `CHANGELOG.md`: the entries below.
- `ARCHITECTURE.md`: the metadata flow (generator → `DataRecords` → builder/mapper).
- `pending-adjustments.md`: System.Events (stores and entities need `[DataRecord]`; annotations to drop), AspNetCore.Net
  and AotProbe (through System.Events), and the follow-up bringing System.AsyncPaged and System.Handlers under the same
  rule (reference and flow the generators; AsyncPaged's checked-in `.g.cs` and drift test removed; `PagedOperatorGenerator`
  moved from `CompilationProvider` to `ForAttributeWithMetadataName`; Handlers' assembly scanning and open-generic
  built-in behaviors replaced by the generated registrations).

## Breaking changes (to document)

1. Every entity, and every non-scalar type read from raw SQL, needs `[DataRecord]` or `[assembly: DataRecord(typeof(T))]`;
   otherwise the first use throws `InvalidOperationException`. Projections to anonymous types and DTOs do not.
2. The trim/AOT attributes are removed from the public API. Callers are unaffected; implementers of `IDataSqlMapper`,
   `IDataSqlBuilder`, `IDataRepository<TData>` or `IDataUnitOfWork` remove them from their implementations.
3. `DataSqlBuilderBase.IsDatabaseGeneratedIdentity(PropertyInfo)` becomes `IsDatabaseGeneratedIdentity(DataColumnMetadata)`.
4. `AddXDataRepositories(ServiceLifetime, params IEnumerable<Assembly>)` is removed; call the generated
   `AddXDataRepositoriesGenerated(lifetime)`.
5. `IDataRepository<TData>` gains `UpdateAsync(TData, CancellationToken)` and `DeleteAsync(TData, CancellationToken)`.
6. Xpandables.Data depends on Xpandables.Generators; Xpandables.Generators is no longer a development dependency.
7. `IDataSqlBuilder` gains `BuildUpdate<TEntity>(TEntity entity)` and `BuildDelete<TEntity>(TEntity entity)` (the
   statements of Section 4), implemented by `DataSqlBuilderBase`.

## Section 7 — Tests

- System.Generators.Tests: `DataRecordGenerator` output for a class, a record with a primary constructor, `init` and
  `required` members, the assembly form, composite keys; each diagnostic; nothing emitted without the attribute;
  `DataQueryArgsGenerator` and the overload generator unchanged or snapshot-pinned; the repository registration.
- System.Data.Tests: every test entity gets `[DataRecord]`; parity tests that read the same rows as the reflection
  mapper did (constructor choice, absent columns, nullable value types, enums by name and by value, `byte[]`, date
  types); the G1 error; server and client projections, including anonymous types and joins; the compiled-selector cache
  (same shape compiles once; different constants give different results); update/delete by entity, composite key,
  stale token and missing row → `DBConcurrencyException`, keyless type → `InvalidOperationException`, a version column
  incremented in the row and on the entity so a second update of the same instance succeeds.
- System.Data.IntegrationTests: entities get `[DataRecord]`; update/delete with concurrency on PostgreSQL, MySQL and
  SQL Server (`rowversion`).
- The flow check of Section 5 (pack, probe, AOT publish).
- The public-API snapshot updated.

## Review Focus (for the final reviewer)

1. Result sets whose columns are missing, reordered, extra or aliased differently read the same values as the
   reflection mapper did, and a plan built for one reader shape is never used for another.
2. Two selectors that differ only in captured or constant values never share a value through the compiled-selector
   cache.
3. An update or delete never succeeds silently when no row matched, and never matches a row by anything but its full
   key and its tokens.
4. A project that references Xpandables.Data and declares nothing gets no generated code, no warnings and no
   duplicate `CompiledDataQueryExtensions`.
5. Nothing in System.Data calls an API that is `[RequiresUnreferencedCode]` or `[RequiresDynamicCode]`, directly or
   through a suppression.

## Out of scope (D3b)

Dialect architecture (including the O(n²) SQL text and Oracle `''` as NULL), immutable `DataQueryBuilder`,
`NullSemantics` enum, refreshing a `[Timestamp]` after an update, and the D1 deferred minors (nullable enum names,
unknown-total caching, predicate-merge order, builder override bypass).
