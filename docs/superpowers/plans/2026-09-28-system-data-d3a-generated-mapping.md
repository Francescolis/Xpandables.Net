# System.Data (Xpandables.Data) review D3a — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans (owner's choice: inline execution by the
> plan author, one final whole-branch review). Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make Xpandables.Data AOT-compliant by design: entity and result types described by generated metadata
(`[DataRecord]`), rows read by generated readers, projections compiled from the selector only, the SQL builder fed by
metadata, update/delete by entity with optimistic concurrency, compiled-query overloads and repository registrations
generated, and Xpandables.Generators flowing to every consumer of Xpandables.Data.

**Architecture:** Tasks in dependency order on branch `review/system-data-d3a`: workspace (0); generator groundwork (1);
runtime metadata API (2); `DataRecordGenerator` with a parity check against the reflection mapper (3); mapper on
metadata (4); projections and the compiled-selector cache (5); builder on metadata and removal of every trim/AOT
annotation (6); update/delete by entity (7); generated compiled-query overloads (8); generated repository
registrations (9); packaging and flow check (10); docs (11); final verification (12).

**Tech Stack:** .NET 10 / C# latest, Roslyn incremental generators (netstandard2.0, Microsoft.CodeAnalysis.CSharp as
already referenced by System.Generators), xUnit 2.9.3, Microsoft.Data.Sqlite 10.0.0, PublicApiGenerator 11.5.4,
Testcontainers (PostgreSQL, MySQL, SQL Server); BCL `UnsafeAccessorAttribute`, `ModuleInitializerAttribute`,
`System.Data.DBConcurrencyException`, `System.ComponentModel.DataAnnotations(.Schema)` attributes.

**Spec:** `docs/superpowers/specs/2026-09-28-system-data-d3a-generated-mapping-design.md` (binding; decisions G1–G5).

## Global Constraints

- Version stays `10.1.0` (unreleased). Other libraries unchanged (System.Generators is edited: it hosts the generation).
- Never edit another library; breakages → `docs/superpowers/pending-adjustments.md`.
- No reflection fallback, no feature switch. No `[RequiresUnreferencedCode]`, `[RequiresDynamicCode]`,
  `[DynamicallyAccessedMembers]` or `[UnconditionalSuppressMessage]` added to System.Data; at the end none of the first
  three remains in its public API.
- Green after every commit (SDK container, `.superpowers/sdd/2026-09-28-system-data-d3a-generated-mapping/green.sh`):
  System.Data and System.Generators build with 0 warnings; System.Data.Tests and System.Generators.Tests all pass
  (public-API snapshot included).
- Integration tests (`integration.sh`) green at Tasks 4, 7 and 12.
- Every public signature/behavior change listed in BREAKING-CHANGES `## 10.1.0` (Before/After, **Why**, **Migration**),
  MIGRATION ("Migrating to Xpandables.Data 10.1.0"), CHANGELOG (`### Xpandables.Data — System.Data review (D3a)`).
- Generators: gated (nothing emitted without their trigger), Parser/Model/Emitter files, models compared by value
  (`EquatableArray`, `LocationInfo`), no `Location`/`ISymbol`/`Compilation` held in a model.
- Style: tabs, file-scoped namespaces, UTF-8 BOM, CRLF, final newline; Apache header on new shipped files; commit
  trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- The plan specifies each test (name + exact assertion) and the implementation shape; the author executes inline.

## Review Focus

1. Result sets with missing, reordered or extra columns read the same values as the reflection mapper did —
   Task 3 `GeneratedReader_MatchesReflectionMapper` (theory over shapes), Task 4 `PlanIsPerReaderShape`.
2. Selectors that differ only in constants or captured values never share a value through the cache — Task 5
   `SameShape_DifferentConstants_GiveTheirOwnResults`, `SameShape_DifferentCapturedLocals_GiveTheirOwnResults`.
3. An update/delete never succeeds silently and matches by full key and tokens only — Task 7
   `UpdateStaleVersion_ThrowsAndChangesNothing`, `DeleteMissingRow_Throws`, `CompositeKey_MatchesOnlyTheFullKey`.
4. A project referencing Xpandables.Data that declares nothing gets no generated code and no warnings — Task 8
   `ConsumerWithoutMarker_GetsNoOverloads`, Task 9 `NoRepositories_EmitsNothing`, Task 10 flow check (empty probe).
5. Nothing in System.Data reaches a `[RequiresUnreferencedCode]`/`[RequiresDynamicCode]` API — Task 6
   `NoPublicMember_CarriesTrimOrAotRequirements` plus the Release build with `IsAotCompatible` and 0 warnings, Task 10
   AOT publish with 0 warnings.

---

### Task 0: Workspace

**Files:** `.superpowers/sdd/2026-09-28-system-data-d3a-generated-mapping/{progress.md,green.sh,integration.sh,flow.sh}` (git-ignored).

- [ ] Create the workspace with `sdd-workspace`; ledger first line
  `# SDD ledger — plan: docs/superpowers/plans/2026-09-28-system-data-d3a-generated-mapping.md`.
- [ ] Copy `green.sh` and `integration.sh` from the D2 workspace, `W=` → the D3a workspace; defaults
  `LIBS="System.Generators/System.Generators.csproj System.Data/System.Data.csproj"`,
  `TESTS="System.Generators.Tests/System.Generators.Tests.csproj System.Data.Tests/System.Data.Tests.csproj"`.
- [ ] Run `green.sh` → Expected: both libraries 0 warnings; record the baseline test counts in the ledger. No commit.

### Task 1: Generator groundwork — shared model types, `DataQueryArgsGenerator` to the standard

**Files:** new `System.Generators/Shared/EquatableArray.cs`, `System.Generators/Shared/LocationInfo.cs`,
`System.Generators/Shared/DiagnosticInfo.cs`; `System.Generators/HandlerSourceGenerator.Model.cs` (remove the nested
copies); split `System.Generators/DataQueryArgsGenerator.cs` into `DataQueryArgsGenerator.cs` (pipeline),
`.Parser.cs`, `.Model.cs`, `.Emitter.cs`; test `System.Generators.Tests/DataQueryArgsGeneratorTests.cs`.

**Interfaces — Produces:**
- `internal readonly struct EquatableArray<T>(ImmutableArray<T> items) : IEquatable<EquatableArray<T>> where T : IEquatable<T>`
  (moved verbatim from `HandlerSourceGenerator.Model.cs`, namespace `System.Generators`), plus
  `internal static EquatableArray<T> ToEquatableArray<T>(this IEnumerable<T> items)`;
- `internal sealed record LocationInfo(string Path, TextSpan Span, LinePositionSpan Lines)` with `ToLocation()` and
  `From(Location?)` (moved verbatim);
- `internal sealed record DiagnosticInfo(DiagnosticDescriptor Descriptor, LocationInfo? Location, EquatableArray<string> Arguments)`
  with `Diagnostic ToDiagnostic()`;
- `DataQueryArgsGenerator` tracking name `internal const string TypesStep = "DataQueryArgsTypes";`.

- [ ] RED: `DataQueryArgsGeneratorTests.UnchangedInput_IsCached` — run the generator driver twice
  (`CSharpGeneratorDriver.Create(new[] { generator.AsSourceGenerator() }, driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true))`),
  second run on the same compilation plus an unrelated added syntax tree; assert every output of step `TypesStep` has
  reason `Cached` or `Unchanged`. Fails today: no tracking name, and the model carries `ImmutableArray<Diagnostic>`.
- [ ] GREEN: `Parser.Parse(GeneratorAttributeSyntaxContext, CancellationToken)` returns
  `ArgsTypeModel(string HintName, string Namespace, EquatableArray<ContainerModel> Containers, string Keyword, string Name, EquatableArray<SlotModel> Slots, PlaceholderModel Placeholder, EquatableArray<DiagnosticInfo> Diagnostics)`;
  `Emitter.Emit(ArgsTypeModel)` returns the same text the current `Emit` produces (existing tests pin it);
  `HandlerSourceGenerator` uses the shared types. No output change.
- [ ] `green.sh` → all existing generator tests pass unchanged, new test passes.
- [ ] Commit "Share the generator model types; bring DataQueryArgsGenerator to the Parser/Model/Emitter standard".

### Task 2: Runtime metadata API

**Files:** new in `System.Data/`: `DataRecordAttribute.cs`, `DataRecordMetadata.cs` (both classes),
`DataColumnMetadata.cs` (record + `DataColumnGeneration` + `DataConstructorMetadata`), `DataRecords.cs`,
`DataRecordPlan.cs`, `DataRecordValue.cs`; tests `System.Data.Tests/DataRecordMetadataTests.cs` with a hand-written
`NoteMetadata : DataRecordMetadata<Note>` in the test file.

**Interfaces — Produces** (exact, spec Section 1):
- `[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)] public sealed class DataRecordAttribute : Attribute { public DataRecordAttribute(); public DataRecordAttribute(Type recordType); public Type? RecordType { get; } }`;
- `public abstract class DataRecordMetadata { protected DataRecordMetadata(Type recordType, string table, string? schema, IReadOnlyList<DataColumnMetadata> columns, IReadOnlyList<DataConstructorMetadata> constructors, bool hasParameterlessConstructor); RecordType; Table; Schema; Columns; Keys (columns with IsKey, in column order); Constructors; HasParameterlessConstructor; public abstract object ReadObject(DbDataReader reader, DataRecordPlan plan); public abstract object? GetValueObject(object record, int column); public abstract void IncrementVersionObject(object record); }`;
- `public abstract class DataRecordMetadata<T> : DataRecordMetadata { protected DataRecordMetadata(string table, string? schema, IReadOnlyList<DataColumnMetadata> columns, IReadOnlyList<DataConstructorMetadata> constructors, bool hasParameterlessConstructor); public abstract T Read(DbDataReader reader, DataRecordPlan plan); public abstract object? GetValue(T record, int column); public abstract void IncrementVersion(T record); }`
  with sealed overrides of the object forms (`ReadObject` → `Read`, …; `IncrementVersionObject` on a value type
  throws `NotSupportedException`: a boxed copy would be incremented);
- `public sealed record DataColumnMetadata(string PropertyName, string ColumnName, Type ClrType, string? SqlTypeName, bool IsNullable, bool IsKey, DataColumnGeneration Generation, bool IsConcurrencyToken, bool CanWrite);`
- `public enum DataColumnGeneration { None, Identity, Computed, RowVersion }`;
- `public sealed record DataConstructorMetadata(IReadOnlyList<string> ParameterNames, IReadOnlyList<int> ParameterColumns);`
- `public static class DataRecords { Register<T>(DataRecordMetadata<T>); Get<T>(); Get(Type); TryGet(Type, out DataRecordMetadata?); }`
  — `ConcurrentDictionary<Type, DataRecordMetadata>` plus a `static class Cache<T> { public static DataRecordMetadata<T>? Value; }`
  for the generic fast path; registering a type twice keeps the first (two assemblies may both list a third-party type);
- `public sealed class DataRecordPlan { public static DataRecordPlan Create(DataRecordMetadata metadata, DbDataReader reader, int start = 0, int end = -1); public static DataRecordPlan Sequential(DataRecordMetadata metadata, int start); public int Constructor { get; } public ReadOnlySpan<int> ArgumentOrdinals { get; } public ReadOnlySpan<int> ColumnOrdinals { get; } }`;
- `public static class DataRecordValue { public static T Read<T>(DbDataReader reader, int ordinal); public static object? ReadObject(DbDataReader reader, int ordinal, Type type); }` —
  `DataScalarConverter.Convert<T>(reader.GetValue(ordinal))` / `DataScalarConverter.Convert(value, type)`.

`DataRecordPlan.Create` reproduces the reflection mapper's rules (`DataSqlMapper.BuildRowPlan`, `SelectConstructor`,
`ResolveOrdinal`): a column lookup over `[start, end)` by name, `OrdinalIgnoreCase`, first occurrence wins; when the
type has a parameterless constructor it is used (`Constructor = -1`); otherwise the constructor with the most
parameters all of which resolve (parameter → its property's column name when `ParameterColumns[i] >= 0`, else a
column named like the parameter) — none resolves → `InvalidOperationException("No suitable public constructor was found for '<type>'.")`;
each column gets the ordinal of its column name, else of its property name, when `CanWrite` and not set by the chosen
constructor (property name equal to a parameter name, `OrdinalIgnoreCase`), else -1; no constructor and no bound
column → the mapper's existing "No column of the result set maps to a writable property of …" error.
`Sequential(metadata, start)` → `Constructor` as above resolved against the metadata's own column order, column `i`
at `start + i` (used for server projections that expand an entity, whose columns come in metadata order).

- [ ] RED tests:
  - `Get_Unregistered_ThrowsTheG1Message` (message equals the spec text with the type's name);
  - `Register_Twice_KeepsTheFirst`;
  - `Plan_BindsColumnsByColumnNameThenPropertyName` (reader over `SELECT 1 AS note_id, 'a' AS Text` with metadata
    column `Id` → `note_id`: ordinals `[0, 1]`);
  - `Plan_AbsentColumn_IsMinusOne`;
  - `Plan_PrefersParameterlessConstructor`;
  - `Plan_PicksTheWidestResolvableConstructor` (two constructors, the wider one lacks a column → the narrower);
  - `Plan_NoResolvableConstructor_Throws`;
  - `Plan_NothingBound_Throws`;
  - `Plan_Range_OnlySeesItsColumns` (`start = 2, end = 4`);
  - `Keys_AreTheKeyColumnsInOrder`;
  - `ValueType_IncrementVersionObject_Throws`.
- [ ] GREEN as above. Update the public-API snapshot (new types only).
- [ ] Commit "Add the data record metadata API".

### Task 3: `DataRecordGenerator`

**Files:** new `System.Generators/DataRecordGenerator.cs`, `.Parser.cs`, `.Model.cs`, `.Emitter.cs`;
`System.Generators/AnalyzerReleases.Unshipped.md` (XDR001–XDR004); tests
`System.Generators.Tests/DataRecordGeneratorTests.cs`, `System.Data.Tests/DataRecordGenerationTests.cs`.

**Interfaces — Consumes:** Task 1 shared types; Task 2 API. **Produces:** for each record type, in the declaring
compilation, an `internal sealed class {SafeName}DataRecordMetadata : global::System.Data.DataRecordMetadata<T>`
in namespace `System.Data.Generated`, and one `internal static class {AssemblySafeName}DataRecordRegistrations` with a
`[ModuleInitializer] internal static void Register()` calling `DataRecords.Register(new …())` for each type
(hint names `{FullyQualifiedSafeName}.DataRecord.g.cs` and `DataRecords.Registrations.g.cs`).

Pipeline: `ForAttributeWithMetadataName("System.Data.DataRecordAttribute", predicate: TypeDeclarationSyntax or CompilationUnitSyntax, transform: Parser.Parse)`
— for a compilation unit, each `[assembly: DataRecord(typeof(X))]` yields X; `.WithTrackingName("DataRecordTypes")`;
`Collect()` for the registration file. Model: `RecordModel(string FullyQualifiedName, string SafeName, bool IsValueType, string Table, string? Schema, EquatableArray<ColumnModel> Columns, EquatableArray<ConstructorModel> Constructors, bool HasParameterlessConstructor, bool UsesUnsafeConstruction, EquatableArray<DiagnosticInfo> Diagnostics)`,
`ColumnModel(string PropertyName, string ColumnName, string TypeName, string ClrTypeOfExpression, string? SqlTypeName, bool IsNullable, bool IsKey, string Generation, bool IsConcurrencyToken, bool CanWrite, SetterKind Setter)`
with `SetterKind { None, Direct, UnsafeAccessor }`, `ConstructorModel(EquatableArray<ParameterModel> Parameters)`.

Parser rules (spec Section 1):
- columns: public instance non-indexer properties with a public getter, declared on the type or its bases, without
  `[NotMapped]`; `ColumnName` = `[Column(Name)]` ?? property name; `SqlTypeName` = `[Column].TypeName`;
  `IsKey` = `[Key]`, else (no `[Key]` anywhere) the property named `Id`; `Generation` = Identity/Computed from
  `[DatabaseGenerated]`, RowVersion from `[Timestamp]`; `IsConcurrencyToken` = `[Timestamp]` or `[ConcurrencyCheck]`;
  `IsNullable` = `[Required]` → false, value type → `Nullable<>`, reference type → annotation is not `NotAnnotated`
  (oblivious counts as nullable); `CanWrite` = has a `set` or `init` accessor accessible from the declaring assembly;
  `Setter` = Direct for a public `set`, UnsafeAccessor for `init` or a non-public setter, None otherwise;
- constructors: public instance constructors with ≥1 parameter; `ParameterColumns[i]` = index of the column whose
  property name equals the parameter name (`OrdinalIgnoreCase`), else -1; `HasParameterlessConstructor` = a public
  parameterless constructor exists (structs always); `UsesUnsafeConstruction` = a class with `required` members whose
  parameterless constructor lacks `[SetsRequiredMembers]`;
- table: `[Table(Name, Schema)]` ?? type name;
- diagnostics: XDR001 no parameterless constructor and no public constructor with parameters; XDR002 a column whose
  type is not a scalar (the `ScalarTypes` set: primitives, enums, string, decimal, Guid, DateTime, DateTimeOffset,
  DateOnly, TimeOnly, TimeSpan, byte[], Int128, UInt128, Half, and their nullable forms); XDR003 generic, abstract,
  static, or not accessible from the declaring assembly (private/protected nested, file-local); XDR004 a
  `[ConcurrencyCheck]` property that is not `int`/`long`, has no `set` accessor, or is declared on a struct. A type
  with an error emits nothing.

Emitter shape (per record):
```csharp
internal sealed class OrderDataRecordMetadata : global::System.Data.DataRecordMetadata<global::App.Order>
{
	public OrderDataRecordMetadata() : base("Orders", "sales",
		[ new("Id", "Id", typeof(int), null, false, true, global::System.Data.DataColumnGeneration.Identity, false, true), … ],
		[ new(["id", "name"], [0, 1]) ],
		hasParameterlessConstructor: false) { }

	public override global::App.Order Read(global::System.Data.Common.DbDataReader reader, global::System.Data.DataRecordPlan plan)
	{
		global::System.ReadOnlySpan<int> a = plan.ArgumentOrdinals;
		global::App.Order record = plan.Constructor switch
		{
			0 => new global::App.Order(global::System.Data.DataRecordValue.Read<int>(reader, a[0]), …),
			_ => new global::App.Order(),   // or Construct() via [UnsafeAccessor(UnsafeAccessorKind.Constructor)] when UsesUnsafeConstruction
		};
		global::System.ReadOnlySpan<int> c = plan.ColumnOrdinals;
		if (c[1] >= 0) record.Name = global::System.Data.DataRecordValue.Read<string>(reader, c[1]);
		if (c[2] >= 0) Set_Created(record, global::System.Data.DataRecordValue.Read<global::System.DateTime>(reader, c[2]));  // init / non-public
		return record;
	}

	public override object? GetValue(global::App.Order record, int column) => column switch { 0 => record.Id, 1 => record.Name, …, _ => throw new global::System.ArgumentOutOfRangeException(nameof(column)) };

	public override void IncrementVersion(global::App.Order record) { record.Version++; }   // empty body without a version column

	[global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Method, Name = "set_Created")]
	private static extern void Set_Created(global::App.Order record, global::System.DateTime value);
}
```
For a struct: the local is a struct variable, UnsafeAccessor setters take `ref T`, and `IncrementVersion` has an
empty body (a version column on a struct is XDR004).

- [ ] RED generator tests (stubs of the Task 2 API declared in source, as `DataQueryArgsGeneratorTests` does, plus
  `System.ComponentModel.DataAnnotations(.Schema)` from the reference assemblies):
  - `Class_WithTableColumnKeyAndGenerated_EmitsMetadata` (asserts the `base(...)` arguments text);
  - `PositionalRecord_EmitsConstructorReader`;
  - `InitAndRequiredMembers_UseUnsafeAccessors`;
  - `AssemblyForm_EmitsForAReferencedType`;
  - `CompositeKey_MarksEveryKey`, `NoKeyAttribute_IdIsTheKey`;
  - `NullableAnnotations_DriveIsNullable` (`string`, `string?`, `[Required] string?`, `int?`, oblivious under `#nullable disable`);
  - `XDR001_NoUsableConstructor`, `XDR002_UnsupportedColumnType`, `XDR003_GenericType`, `XDR003_PrivateNestedType`,
    `XDR004_ConcurrencyCheckNotIntegral`, `XDR004_ConcurrencyCheckInitOnly`, `XDR004_ConcurrencyCheckOnStruct`;
  - `NoAttribute_EmitsNothing`;
  - `UnchangedInput_IsCached` (as Task 1);
  - every positive test also `AssertCompiles`.
- [ ] RED runtime parity (`System.Data.Tests`, SQLite, real generator through the existing analyzer reference; each
  type below declared with `[DataRecord]` in the test file): `GeneratedReader_MatchesReflectionMapper` theory — for
  each (type, SELECT) pair read the row with `DataRecords.Get<T>().Read(reader, DataRecordPlan.Create(...))` and with
  `new DataSqlMapper().MapToResult<T>(reader)` and assert `Assert.Equivalent(expected, actual, strict: true)`:
  settable class; positional record; class with a wider unresolvable constructor; absent column; extra column;
  reordered columns; `[Column]`-renamed column; nullable `int?` NULL; enum stored as integer and as text; `byte[]`;
  `DateOnly`/`TimeOnly`/`DateTimeOffset`; struct with settable properties; `init` properties.
- [ ] GREEN: implement the generator. Record XDR001–XDR004 in `AnalyzerReleases.Unshipped.md`.
- [ ] Commit "Generate data record metadata and row readers".

### Task 4: Mapper on metadata; test entities declared

**Files:** `System.Data/DataSqlMapper.cs`, `System.Data/IDataSqlMapper.cs`, `System.Data/EntityColumns.cs` (deleted
when unused), every `System.Data.Tests` and `System.Data.IntegrationTests` entity type (add `[DataRecord]`);
tests `System.Data.Tests/DataSqlMapperTests.cs`, `DataSqlMapperRulesTests.cs`.

**Interfaces — Consumes:** Task 2, Task 3. **Produces:** `DataSqlMapper` with no reflection over result types:
- `MapToResult<TResult>(reader)`: scalar → converter; else `DataRecords.Get<TResult>()` read with the reader's plan;
- `MapToResult<TData, TResult>(query, reader, layout)`: identity/entity path via metadata (projection paths stay on
  the current code until Task 5, which removes them);
- the reader-scoped cache becomes `ConditionalWeakTable<DbDataReader, ReaderPlans>` holding
  `Dictionary<(DataRecordMetadata, int Start, int End), DataRecordPlan>` rebuilt when the reader's shape changes
  (`EnsureShape` kept);
- removed: `_typeMetadataCache`, `_setterCache`, `_ctorDelegateCache`, `_activatorCache`, `_ctorParamNamesCache`,
  `BuildRowPlan`, `SelectConstructor`, `GetCompiledSetter`, `GetCompiledCtorFactory`, `GetCompiledActivator`.

- [ ] RED:
  - `UnregisteredResult_ThrowsTheG1Message` (a plain class read through `QueryRawAsync<T>`);
  - `PlanIsPerReaderShape` (one mapper, two readers over different column orders for the same type, both correct);
  - `MapToResult_UsesTheRegisteredMetadata` (a hand-registered metadata whose `Read` returns a sentinel is the one used).
- [ ] GREEN: switch the entity/raw paths; add `[DataRecord]` to every test entity until the suite is green again (the
  failing tests name each type through the G1 message). The Task 3 parity test now compares against expected values
  captured from the reflection mapper's output (inline in the theory data), since the reflection mapper is gone.
- [ ] `green.sh`; `integration.sh` (entities in System.Data.IntegrationTests annotated).
- [ ] Commit "Read entities through generated metadata"; BREAKING row 1 (records must be declared); CHANGELOG.

### Task 5: Projections and the compiled-selector cache

**Files:** new internal `System.Data/SelectorShape.cs` (structural key + constant hoisting),
`System.Data/SelectorCompiler.cs` (bounded cache and the three compiled forms); `System.Data/DataSqlMapper.cs`,
`System.Data/DataRepository.cs:527` (the `selector.Compile()` there goes through the cache); tests
`System.Data.Tests/DataProjectionTests.cs`, `System.Data.Tests/SelectorCacheTests.cs`.

**Interfaces — Produces (internal):**
- `SelectorShape.Create(LambdaExpression selector) → (SelectorShape Key, object?[] Constants, LambdaExpression Hoisted)`:
  one `ExpressionVisitor` pass that replaces each `ConstantExpression` (including closure objects) with
  `Expression.Convert(Expression.ArrayIndex(constants, Expression.Constant(i)), node.Type)`, records the value, and
  writes a token list (`NodeType`, `Type`, `MemberInfo`/`MethodInfo`/`ConstructorInfo`, parameter index, constant
  slot index); `SelectorShape` compares the token lists with `Equals` element by element and caches its hash;
- `SelectorCompiler.Client<TData, TResult>(LambdaExpression selector) → Func<TData, TResult>`: cached
  `Func<object?[], TData, TResult>` built with `Expression.Lambda<Func<object?[], TData, TResult>>`, bound to this
  selector's constants;
- `SelectorCompiler.ClientMulti(LambdaExpression selector) → Func<object?[], object>` (joins): parameter `i` replaced
  by `Expression.Convert(Expression.ArrayIndex(entities, i), Pi)`, compiled as `Func<object?[], object?[], object>`;
- `SelectorCompiler.Server<TResult>(LambdaExpression selector) → Func<DbDataReader, TResult>`: `NewExpression`
  argument `i` and `MemberInitExpression` constructor arguments then bindings, in order, replaced by
  `Expression.Convert(Expression.Call(ReadObjectMethod, reader, Expression.Constant(ordinal), Expression.Constant(type)), type)`
  where `ReadObjectMethod = ((Func<DbDataReader, int, Type, object?>)DataRecordValue.ReadObject).Method`;
  an entity-typed binding (a selector parameter) is replaced by a read through
  `DataRecords.Get(type).ReadObject(reader, DataRecordPlan.Sequential(metadata, ordinal))` and advances the ordinal by
  its column count; any other body shape → `NotSupportedException` naming the selector;
- cache: `ConcurrentDictionary<(SelectorShape, Kind), Delegate>`, cleared when `Count > 1024`
  (`// ponytail: clear-all on overflow; an LRU if a workload thrashes it`).

- [ ] RED:
  - `ServerProjection_AnonymousType` (`Select(n => new { n.Id, Upper = n.Text })` without `[DataRecord]` on the anonymous type);
  - `ServerProjection_DtoWithConstructorAndInitializer` (`new Dto(n.Id) { Text = n.Text }`);
  - `ServerProjection_ConstructorWithoutMembers` (`new Pair(n.Id, n.Text)` — no aliases, read by position);
  - `ServerProjection_EntityBinding` (`new { Note = n, n.Id }` over a join-free query);
  - `ClientProjection_MethodCall` (`n => Format(n)` with a local static method);
  - `JoinSelector_ReadsEachEntityFromItsRange`;
  - `SameShape_CompilesOnce` (two `DataQuery` instances with the same selector shape → `SelectorCompiler.CompiledCount` rises by 1; internal counter visible through `InternalsVisibleTo`, already granted to the tests — verify, else ruling);
  - `SameShape_DifferentConstants_GiveTheirOwnResults` (`n => n.Text + "a"` vs `n => n.Text + "b"`);
  - `SameShape_DifferentCapturedLocals_GiveTheirOwnResults` (a loop capturing `suffix` twice, results differ);
  - `DifferentStaticMethodsSameName_AreDifferentShapes` (`A.Map(n)` vs `B.Map(n)`);
  - `Cache_IsBounded` (1,100 distinct shapes → count ≤ 1,024).
- [ ] GREEN: mapper's server/client/multi paths use `SelectorCompiler`; delete the old projector/multi-plan code and
  the remaining `Expression.Lambda(...)` without delegate type, `Expression.New(Type)`, `GetProperties` in the mapper.
- [ ] Commit "Compile projections from the selector alone; cache them by shape".

### Task 6: Builder on metadata; trim/AOT annotations removed

**Files:** `System.Data/DataSqlBuilderBase.cs`, `System.Data/IDataSqlBuilder.cs`, the five dialect builders,
`System.Data/IDataSqlMapper.cs`, `DataSqlMapper.cs`, `IDataRepository.cs`, `DataRepository.cs`, `IDataUnitOfWork.cs`,
`DataUnitOfWork.cs`, `IDataQuery.cs`, `DataQuery.cs`, `CompiledDataQuery.cs`, `CompiledDataQueryExtensions.cs`,
`DataQuerySource.cs`, `DependencyInjection/*.cs`; tests `System.Data.Tests/DataPackagingTests.cs`,
`NativeAotReadinessTests.cs`, the builder tests that call `IsDatabaseGeneratedIdentity`.

**Interfaces — Produces:**
- `DataSqlBuilderBase`: `GetColumnMappings<TEntity>()`, `GetColumnBindingsForType(Type)`, `GetInsertColumns`,
  `PrepareIdentityInsert`, `GetTableNameForType(Type)` read `DataRecords.Get(type)`; `InsertColumn` holds
  `(int ColumnIndex, ColumnBinding Column)`; values through `metadata.GetValueObject(entity, index)`;
  `IsNullableProperty`, `_nullabilityContext`, `BuildColumnBindingsFromType` deleted;
- `protected virtual bool IsDatabaseGeneratedIdentity(DataColumnMetadata column)` (replaces the `PropertyInfo` overload);
- no `[RequiresUnreferencedCode]`/`[RequiresDynamicCode]` left in System.Data; `[DynamicallyAccessedMembers]` only as
  `PublicConstructors` on implementation type parameters handed to Microsoft.Extensions.DependencyInjection
  (`AddScoped<TService, TImplementation>`, `ActivatorUtilities`, `DataBuilder.AddRepository`), which MS.DI requires —
  a trim-safe annotation, not a requirement.

- [ ] RED:
  - `NoPublicMember_CarriesTrimOrAotRequirements` (replaces `ReflectionMapperMembers_AreAnnotated`): every public or
    protected member of every exported type of `Xpandables.Data`, and every generic parameter of those members and
    types, has no `RequiresUnreferencedCodeAttribute` or `RequiresDynamicCodeAttribute`, and any
    `DynamicallyAccessedMembersAttribute` is exactly `PublicConstructors` on a type parameter constrained to a class
    handed to DI;
  - `IsDatabaseGeneratedIdentity_ReadsTheColumnMetadata` (a derived builder overriding the new signature is called for
    `PrepareIdentityInsert`);
  - `TableName_ComesFromTheMetadata` (a hand-registered metadata with table `"t_x"` and schema `"s"` renders `"s"."t_x"`).
- [ ] GREEN: switch the builder; remove the attributes file by file; build System.Data Release — with
  `IsAotCompatible` already on, any remaining reflection shows as IL2xxx/IL3xxx errors: fix each at its root (no
  suppression). Update `NativeAotReadinessTests` where it asserted annotations. Public-API snapshot updated.
- [ ] Commit "Feed the SQL builder from generated metadata; drop the trim and AOT annotations"; BREAKING rows 2 and 3.

### Task 7: Update and delete by entity, optimistic concurrency

**Files:** `System.Data/IDataSqlBuilder.cs`, `System.Data/DataSqlBuilderBase.cs`, `System.Data/IDataRepository.cs`,
`System.Data/DataRepository.cs`; tests `System.Data.Tests/DataRepositoryEntityWriteTests.cs`,
`System.Data.IntegrationTests/EntityConcurrencyTests.cs`.

**Interfaces — Produces:**
- `IDataSqlBuilder.BuildUpdate<TEntity>(TEntity entity)` / `BuildDelete<TEntity>(TEntity entity)` (`where TEntity : class`),
  implemented in `DataSqlBuilderBase`:
  - UPDATE: `UPDATE <table> SET <c> = @p, … [, <version> = <version> + 1 …] WHERE <key> = @k AND … [AND <token> = @t …]`
    — SET = columns with `!IsKey && Generation == None && !IsConcurrencyToken`; version columns (`[ConcurrencyCheck]`)
    incremented in SQL; WHERE = every key, then every token (`[Timestamp]` and `[ConcurrencyCheck]`) compared with the
    entity's value; NULL token value → `<token> IS NULL`;
  - DELETE: `DELETE FROM <table> WHERE <keys> [AND <tokens>]`;
  - no key → `InvalidOperationException("'<type>' has no key: mark its key properties with [Key] or name one 'Id'.")`;
  - nothing to SET and no version column → `InvalidOperationException("'<type>' has no column to update.")`;
- `IDataRepository<TData>.UpdateAsync(TData entity, CancellationToken cancellationToken = default)` and
  `DeleteAsync(TData entity, CancellationToken cancellationToken = default)` returning `Task`; `DataRepository`
  runs the statement through `ExecuteNonQueryAsync` (interceptors, telemetry); 0 rows →
  `DBConcurrencyException($"The {type} with key {keys} was modified or deleted by another user.")` (keys rendered
  `Id=42` / `A=1, B=2`); on UPDATE success `metadata.IncrementVersion(entity)`.

- [ ] RED (SQLite; table `Docs(Id INTEGER PRIMARY KEY, Title TEXT, Version INTEGER NOT NULL)`, record
  `[DataRecord] class Doc { [Key] public int Id { get; set; } public string Title { get; set; } = ""; [ConcurrencyCheck] public int Version { get; set; } }`):
  - `Update_WritesTheColumnsAndIncrementsTheVersion` (row Title changed, Version 1 in row and on the entity);
  - `Update_SameInstanceTwice_Succeeds`;
  - `UpdateStaleVersion_ThrowsAndChangesNothing` (another instance updated first);
  - `DeleteMissingRow_Throws` (`DBConcurrencyException`);
  - `Delete_RemovesOnlyThatRow`;
  - `CompositeKey_MatchesOnlyTheFullKey` (table with `(A, B)` key and rows `(1,1)`,`(1,2)`: deleting `(1,2)` leaves `(1,1)`);
  - `KeylessType_ThrowsBeforeAnySql` (an interceptor records no command);
  - `NullToken_ComparesWithIsNull` (a nullable `[Timestamp] byte[]?` column NULL in the row);
  - `EntityWrites_GoThroughTheInterceptorChain`.
- [ ] RED integration (PostgreSQL, MySQL, SQL Server): `RowVersion_StaleUpdateThrows` (SQL Server `rowversion` with
  `[Timestamp] byte[]`), `Version_UpdateAndStaleUpdate` (all three).
- [ ] GREEN as above. `integration.sh`.
- [ ] Commit "Update and delete an entity by its key with optimistic concurrency"; BREAKING rows 5 and 7; CHANGELOG.

### Task 8: Generated `CompiledDataQueryExtensions`

**Files:** new `System.Generators/CompiledQueryOverloadGenerator.cs` (+ `.Emitter.cs`; the model is the marker's
presence and the arity count, so no parser file); new `System.Data/GenerateCompiledQueryOverloadsAttribute.cs`
(internal); `System.Data/CompiledDataQueryExtensions.cs` reduced to the `partial` declaration with the marker;
`System.Data/System.Data.csproj` (analyzer reference, spec Section 5); tests
`System.Generators.Tests/CompiledQueryOverloadGeneratorTests.cs`.

**Interfaces — Produces:** in System.Data, `public static partial class CompiledDataQueryExtensions` with the same 36
methods as today (QueryAsync, QueryFirstOrDefaultAsync, QuerySingleOrDefaultAsync, CountAsync × `CompiledDataQuery`
of arity 0–8), same XML docs, no trim/AOT attributes. Gate: a type in the compilation carrying
`System.Data.GenerateCompiledQueryOverloadsAttribute` — an `internal` attribute, so no consumer can carry it.

- [ ] RED:
  - `Marker_EmitsThe36Overloads` (count of `public static` methods in the output = 36; the arity-3 `QueryAsync`
    signature text asserted);
  - `ConsumerWithoutMarker_GetsNoOverloads`;
  - the public-API snapshot must be byte-identical for these 36 members to the Task 6 snapshot (proves the generated
    surface equals the hand-written one).
- [ ] GREEN: add `<ProjectReference Include="..\System.Generators\System.Generators.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />`
  to System.Data.csproj (`PrivateAssets` handled in Task 10); generator + emitter; delete the hand-written overloads.
- [ ] Commit "Generate the compiled-query overloads".

### Task 9: Generated repository registrations

**Files:** `System.Generators/ServiceRegistrationGenerator.cs`, `System.Data/DependencyInjection/IDataExtensions.Repositories.cs`;
tests `System.Generators.Tests/ServiceRegistrationGeneratorTests.cs`, `System.Data.Tests/ServiceCollectionExtensionsTests.cs`
(the scanning tests replaced).

**Interfaces — Produces:** when the compilation declares ≥1 non-abstract, sealed, non-generic, accessible class
implementing `System.Data.IDataRepository`, a source `Services.DataRepositories.g.cs`:
```csharp
namespace Microsoft.Extensions.DependencyInjection;
internal static class GeneratedDataRepositoryRegistrationExtensions
{
	public static IServiceCollection AddXDataRepositoriesGenerated(this IServiceCollection services, ServiceLifetime lifetime = ServiceLifetime.Scoped)
	{
		global::System.ArgumentNullException.ThrowIfNull(services);
		global::Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAdd(services,
			new global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor(typeof(global::App.IOrderRepository), typeof(global::App.OrderRepository), lifetime));
		…
		return services;
	}
}
```
one `TryAdd` per (implementation, interface) where the interface derives from `IDataRepository` and is not
`IDataRepository` itself — the scanning method's rule. `AddXDataRepositories(ServiceLifetime, params IEnumerable<Assembly>)` removed.

- [ ] RED: `SealedRepository_IsRegisteredUnderEachRepositoryInterface`, `AbstractOrGenericOrOpen_AreSkipped`,
  `NoRepositories_EmitsNothing`, and in System.Data.Tests `GeneratedRegistration_ResolvesTheRepository` (a sealed
  test repository resolved through `AddXDataRepositoriesGenerated()`).
- [ ] GREEN as above.
- [ ] Commit "Generate repository registrations instead of scanning assemblies"; BREAKING row 4.

### Task 10: Packaging and the flow check

**Files:** `System.Data/System.Data.csproj` (`PrivateAssets="none"` on the generators reference),
`System.Generators/System.Generators.csproj` (remove `<DevelopmentDependency>true</DevelopmentDependency>`),
`System.Data.Tests/DataPackagingTests.cs`; workspace `flow.sh` and `flow-probe/` (git-ignored).

- [ ] RED: `DataPackagingTests.Package_FlowsTheGenerators` — System.Data.csproj contains the System.Generators
  reference with `OutputItemType="Analyzer"` and `PrivateAssets="none"`; System.Generators.csproj has no
  `DevelopmentDependency`.
- [ ] GREEN: the two csproj edits.
- [ ] `flow.sh` (SDK container): `dotnet pack` System.AsyncPaged, System.Generators and System.Data
  `-c Release -o /feed`; unzip the Xpandables.Data `.nuspec` and assert the Xpandables.Generators dependency has no
  `exclude` containing `Analyzers`; then build `flow-probe/Probe.csproj` (`PublishAot=true`,
  `<PackageReference Include="Xpandables.Data" Version="10.1.0" />` from `/feed` only, plus Microsoft.Data.Sqlite and
  Microsoft.Extensions.DependencyInjection) and `dotnet publish -r linux-x64`; Expected: 0 IL2xxx/IL3xxx warnings; run
  the binary: it registers `AddXData(d => d.UseSqlite(...))`, inserts a `[DataRecord]` entity, queries it, projects to
  an anonymous type, updates it, updates a stale copy and prints `DBConcurrencyException` — exit 0. A second probe with
  no `[DataRecord]` and no repository builds with 0 warnings and its `obj/.../generated` folder holds no Xpandables
  source (Review Focus 4). If the nuspec excludes analyzers, ruling: set `PrivateAssets` to what makes pack emit a
  plain dependency, and re-run.
- [ ] Commit "Flow Xpandables.Generators to the consumers of Xpandables.Data"; BREAKING row 6.

### Task 11: Documentation and other libraries

**Files:** `System.Data/README.md`, `BREAKING-CHANGES.md`, `MIGRATION.md`, `CHANGELOG.md`, `ARCHITECTURE.md`,
`System.Generators/README.md` (the new generators and diagnostics), `docs/superpowers/pending-adjustments.md`.

- [ ] README: a `[DataRecord]` section first (both forms, the attributes read, the diagnostics), projections need no
  declaration, `UpdateAsync`/`DeleteAsync(entity)` and concurrency (`[ConcurrencyCheck]` version numbers,
  `[Timestamp]` not refreshed), `AddXDataRepositoriesGenerated`; remove "add Xpandables.Generators yourself".
- [ ] BREAKING rows 1–7 complete (Before/After, Why, Migration); MIGRATION steps; CHANGELOG section; ARCHITECTURE metadata flow.
- [ ] pending-adjustments rows: System.Events (stores/entities need `[DataRecord]`; drop DAM/RUC/RDC on the stores;
  `AddXDataRepositories` scanning if used), AspNetCore.Net and AotProbe (through System.Events), System.AsyncPaged
  and System.Handlers (the generator rule of 2026-09-28: reference and flow the generators; AsyncPaged's checked-in
  `.g.cs` and drift test removed, `PagedOperatorGenerator` on `ForAttributeWithMetadataName`; Handlers' assembly
  scanning and open-generic built-in behaviors replaced by generated registrations).
- [ ] A README check (as D1/D2: the README's code blocks compiled in a scratch project in the workspace).
- [ ] Commit "Document the System.Data review (D3a)".

### Task 12: Final verification

- [ ] `green.sh` (full), `integration.sh`, `flow.sh`; System.Data.Benchmarks builds (`LIBS=System.Data.Benchmarks/System.Data.Benchmarks.csproj TESTS= green.sh`).
- [ ] `grep -rn "RequiresUnreferencedCode\|RequiresDynamicCode\|UnconditionalSuppressMessage" System.Data --include=*.cs` →
  only the D1-justified `SqlParameterBinder` suppressions (provider-type reflection, spec Section 3).
- [ ] Ledger line; then the final whole-branch review (executing-plans).
