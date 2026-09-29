# System.Data (Xpandables.Data) review D3c — value objects, generated columns, mapping follow-ups — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans (owner's standing choice: inline execution by
> the plan author, one final whole-branch review on the most capable model). Steps use checkbox (`- [ ]`) syntax.

**Goal:** Make `[DataValue]` value objects first-class columns and parameters through generated code, read the
database-generated columns back into the entity after `InsertAsync(entity)`/`UpdateAsync(entity)` in the same round
trip, fix the translator's remaining wrong-result shapes, and close the D3a/D3b mapper, generator and dialect-API minors.

**Architecture:** Tasks in dependency order on branch `review/system-data-d3c`. First the translator fixes and the dialect
API changes (Tasks 1–2), then value objects (runtime 3, generator 4, columns 5), then read-back (setter 6, SQL and
repository 7), then the mapper and generator minors (8–9), docs and the AOT probe (10), final verification (11).

**Tech Stack:** .NET 10 / C# latest, Roslyn incremental generators (netstandard2.0), xUnit 2.9.3, Microsoft.Data.Sqlite,
Testcontainers (PostgreSQL 16, MySQL 8.4, SQL Server 2022), PublicApiGenerator; BCL `UnsafeAccessorAttribute`,
`ModuleInitializerAttribute`, `ConditionalWeakTable`.

**Spec:** `docs/superpowers/specs/2026-09-29-system-data-d3c-values-and-generated-columns-design.md` (binding; decisions
C1–C5).

## Global Constraints

- Version stays `10.1.0`. Other libraries are never edited (breakages → `docs/superpowers/pending-adjustments.md`);
  System.Generators is edited.
- AOT by generation: nothing added to System.Data may carry `[RequiresUnreferencedCode]`, `[RequiresDynamicCode]` or a
  trimming suppression; the reflection `op_Implicit` unwrapper and its `[UnconditionalSuppressMessage]` are deleted.
- Green after every commit (`.superpowers/sdd/2026-09-29-system-data-d3c-values-and-generated-columns/green.sh`): both
  libraries at 0 warnings, System.Generators.Tests and System.Data.Tests pass, the public-API snapshot included.
  Integration (`integration.sh`) green at Tasks 5, 7 and 11; `flow.sh` at 11.
- The golden corpus changes only in a task that says so; that task's ledger line names every changed or added case.
- Generators: gated, Parser/Model/Emitter files, value-equatable models (`EquatableArray`, `LocationInfo`,
  `DiagnosticInfo` from `System.Generators/Shared`), a tracking name per pipeline step.
- Public API changes are listed in BREAKING-CHANGES `## 10.1.0`, MIGRATION ("Migrating to Xpandables.Data 10.1.0") and
  CHANGELOG (`### Xpandables.Data — System.Data review (D3c)`).
- Style: tabs, file-scoped namespaces, UTF-8 BOM, CRLF (normalize new files with the workspace `crlf.py`), Apache
  header on shipped files; commit trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **A value object reaching the database by every road** — constant, captured variable, `Contains` list, `SqlFunctions.In`,
   updater constant, raw-SQL interpolation, compiled argument, INSERT/UPDATE by entity — binds its primitive, never the
   wrapper. Tested by Task 3 `Binder_UnwrapsRegisteredValues` and Task 5 `ValueObject_EveryRoad_BindsThePrimitive`.
2. **Nullable value objects** (`OrderId?` struct, a class value object holding null) read NULL as null, write null as
   NULL, and compare with `IS NULL`. Tested by Task 5 `NullableValueObject_RoundTrip`.
3. **Read-back when nothing matches** — an update whose key or version no longer matches must throw
   `DBConcurrencyException` on every dialect, including MySQL's trailing SELECT (`ROW_COUNT() > 0`) and Oracle's
   output parameters. Tested by Task 7 `UpdateStale_Throws_AndLeavesTheEntity` (SQLite + containers) and the Oracle text
   test.
4. **Entities whose generated column cannot be set** (get-only) keep working, with XDR005 at build time. Tested by
   Task 6 `GetOnlyGeneratedColumn_WarnsXdr005_AndIsSkipped`.
5. **Records without generated columns** produce byte-identical SQL to today. Guarded by the golden corpus (Task 7
   changes only cases on records with generated columns).

---

### Task 0: Workspace

- [ ] `sdd-workspace` for this plan; ledger first line `# SDD ledger — plan: docs/superpowers/plans/2026-09-29-system-data-d3c-values-and-generated-columns.md`.
- [ ] Copy `green.sh`, `integration.sh`, `flow.sh`, `crlf.py`, `flow-probe/`, `flow-empty/` from
  `.superpowers/sdd/2026-09-28-system-data-d3b-sql-builder/`; set `W=` to the D3c workspace.
- [ ] `green.sh` → record baseline (Generators 105, Data 973). No commit.

### Task 1: Translator fixes (spec Section 3, items 1–6)

**Files:** `System.Data/DataSqlBuilder.Methods.cs`, `System.Data/DataSqlBuilder.Values.cs`, `System.Data/OracleDialect.cs`,
`System.Data/DataQuery.cs` (`Page`); tests `System.Data.Tests/TranslatorExactnessTests.cs` (new),
`System.Data.Tests/Golden/GoldenCases.cs` (new cases).

- [ ] **RED tests** (`TranslatorExactnessTests`, theories over the five dialects via `SqlGoldenTests.Create`):
  - `ReversedStringTest_Throws` (theory Contains/StartsWith/EndsWith): `Where(o => "abc".Contains(o.Name))` →
    `NotSupportedException` whose message contains "searched text".
  - `IndexOfEmpty_IsZero`: `Where(o => o.Name.IndexOf("") == 0)` → the SQL contains `(0 = ` and none of `CHARINDEX`,
    `STRPOS`, `LOCATE`, `INSTR`.
  - `OracleLength_CoalescesNull`: Oracle `Where(o => o.Name.Length == 0)` contains `(COALESCE(LENGTH(t0."Name"), 0) = :p0)`.
  - `OracleEmptyStringInSet_IsNull`: Oracle `Where(o => EmptyAndX.Contains(o.Name))` with `EmptyAndX = ["", "x"]` →
    `((t0."Name" IN (:p0)) OR t0."Name" IS NULL)` and one parameter `'x'`; Ms keeps `IN (@p0, @p1)`.
  - `NullCapturedMember_ThrowsInvalidOperation`: `Holder h = new() { Inner = null }; Where(o => o.Name == h.Inner!.Text)`
    → `InvalidOperationException` with `InnerException` of type `NullReferenceException` and a message containing
    `h.Inner.Text` (the expression's `ToString()`).
  - `PageOverflow_Literal_Throws`: `DataQuery.For<GoldenOrder>().Page(int.MaxValue, 2)` →
    `ArgumentOutOfRangeException` (param `pageIndex`); `PageOverflow_Slot_ThrowsAtBind`: compiled `Page(a.Value1,
    a.Value2)` bound `(int.MaxValue, 2)` → `OverflowException` from `BuildSelect`.
  Run `green.sh "FullyQualifiedName~TranslatorExactnessTests"` → Expected: FAIL on all but the slot overflow (already
  checked; record that in the ledger).
- [ ] **GREEN.**
  - `WriteStringMatch`: when `GetStringMethodOperands` swapped the operands (the entity member is the argument), throw
    `NotSupportedException($"'{call}' tests a constant against a column: the column is the searched text. Write the
    test on the column ({member}.Contains(…)) or use SqlFunctions.Like.")`. Detect the swap by
    `IsEntityMemberExpression(UnwrapConversion(call.Arguments[0])) && !IsEntityMemberExpression(UnwrapConversion(call.Object!))`.
  - `WriteIndexOfCall`: when `IsEmptyStringConstant(methodCall.Arguments[0])`, write `0` and return.
  - `OracleDialect.WriteLength` → `COALESCE(LENGTH(x), 0)`.
  - `WriteSetMembership`: when `Definition.EmptyStringIsNull`, treat `value is string { Length: 0 }` like `null` in the
    `hasNull` split.
  - `TryEvaluateConstant`: catch `NullReferenceException` from the compiled evaluation and throw
    `new InvalidOperationException($"Evaluating '{expression}' failed: a member was read on null.", exception)`.
  - `DataQueryBuilder.Page` literal path: `int skip; try { skip = checked(pageIndex * pageSize); } catch (OverflowException e) { throw new ArgumentOutOfRangeException(nameof(pageIndex), pageIndex, "pageIndex * pageSize exceeds Int32.MaxValue.") ... }`
    (keep the inner exception).
- [ ] **Golden.** Add cases `string.reversed.contains` (records `!! NotSupportedException`), `string.indexof.empty`,
  `string.length.zero`, `set.emptystring`. Run → review received (only these four added; Oracle `string.length*`
  cases now `COALESCE(LENGTH(`: existing `string.length` changes on Oracle) → approve. Ledger lists them.
- [ ] `green.sh` → PASS. Commit "Make the remaining translator shapes exact or throwing (System.Data review D3c)".

### Task 2: Writer and dialect API (spec Section 3, items 7–10)

**Files:** `System.Data/SqlWriter.cs`, `System.Data/SqlFragment.cs`, `System.Data/SqlValueSet.cs`,
`System.Data/SqlServerDialect.cs`, the four other dialects (`IsZero` → `IsLiteralZero`), `ARCHITECTURE.md`; tests
`System.Data.Tests/SqlWriterTests.cs`, `System.Data.Tests/SqlDialectDefinitionTests.cs`.

- [ ] **RED tests:**
  - `SqlWriterTests.Discard_IsLinear`: a writer; 10,000 times: `Defer` a fragment writing `"x"`, write it, then
    `DiscardTo(position before it)`; read the internal static counter `DiscardVisits` (new, like `AppendedCharacters`)
    before/after → `Assert.InRange(after - before, 0, 20_000)`.
  - `SqlWriterTests.PublicConstructor_AndLiteral`: `new SqlWriter(SqlDialectDefinition.PostgreSql)` then
    `w.Write(w.Literal("a"))` → `"a"`; `SqlDialectDefinitionTests` switch from reflection helpers to the public API where
    possible (keep `Writers.Result` via reflection).
  - `SqlDialectDefinitionTests.LiteralZero`: `w.Literal("0").IsLiteralZero` true.
  - `SqlDialectDefinitionTests.SqlServerTakeWithoutSkip`: a `SqlServerDialect` subclass with `LimitBeforeColumns => false`,
    `new DataSqlBuilder(it).BuildSelect(For<GoldenOrder>().Take(5).Select(o => o.Id))` ends with
    ` ORDER BY (SELECT NULL) OFFSET 0 ROWS FETCH NEXT 5 ROWS ONLY`.
  - `SqlValueSet.CreateParameter` is public: a custom dialect in the test calls it (compile-level RED).
- [ ] **GREEN.** `SqlWriter`: replace `DiscardFrom`'s full scan with a `List<int> _completed` of fragment indexes in
  completion order (append when a fragment finishes); `DiscardFrom(position)` pops from the tail while the entry's
  `Start + Length > position` (or `Start >= position`), marking each `Discarded`, counting pops in
  `[ThreadStatic] _discardVisits` exposed as `internal static long DiscardVisits`. Public
  `SqlWriter(SqlDialectDefinition definition)` (prefix from the definition) and `public SqlFragment Literal(string text)`
  (was internal); remove the unused `SqlWriter(string, List<SqlParameter>)` constructor. `SqlFragment.IsZero` →
  `IsLiteralZero` (update the five dialects). `SqlValueSet.CreateParameter` → public with XML docs.
  `SqlServerDialect.WritePaging`: when `skip` is null and `take` is not, write `ORDER BY (SELECT NULL)` when
  `!hasOrderBy`, then ` OFFSET 0 ROWS FETCH NEXT {take} ROWS ONLY`.
  ARCHITECTURE.md: "the column list is written, cut and rewritten once — still linear".
- [ ] Golden unchanged. Public-API snapshot: review (constructor, `Literal`, `IsLiteralZero`, `CreateParameter`),
  approve. Commit "Keep fragment discards linear; finish the custom-dialect API (System.Data review D3c)".

### Task 3: Value objects — runtime

**Files:** new `System.Data/DataValueAttribute.cs`, `System.Data/DataValues.cs`; modify
`System.Data/DataScalarConverter.cs`, `System.Data/SqlParameterBinder.cs` (delete `BuildUnwrapper`, `_unwrapperCache`
reflection and the suppression), `System.Data/DataSqlBuilder.Values.cs` (`CreateSqlParameter`); tests
`System.Data.Tests/DataValuesTests.cs` (new).

**Produces:**

```csharp
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
public sealed class DataValueAttribute : Attribute
{
	public DataValueAttribute();
	public DataValueAttribute(Type valueType);
	public Type? ValueType { get; }
}

public static class DataValues
{
	public static void Register<TValue, TPrimitive>(Func<TValue, TPrimitive> unwrap, Func<TPrimitive, TValue> wrap, string valueProperty = "Value");
	public static bool IsRegistered(Type valueType);
	internal static bool TryUnwrap(object value, out object? primitive);
	internal static string? ValuePropertyOf(Type valueType);            // the property holding the primitive
	internal static bool TryGetPrimitiveType(Type valueType, [NotNullWhen(true)] out Type? primitive);
	internal static object? Wrap(object? primitive, Type valueType);   // null in → null out
}
```

Implementation: `ConcurrentDictionary<Type, Converter>` with `sealed record Converter(Type Primitive, Func<object, object?> Unwrap, Func<object, object> Wrap)`;
`Register` stores boxed adapters `v => unwrap((TValue)v)` / `p => wrap((TPrimitive)p)!` and keeps the first registration;
lookups on a miss call `RuntimeHelpers.RunModuleConstructor(type.Module.ModuleHandle)` once per type (as `DataRecords`
does), caching negative results in a `ConcurrentDictionary<Type, bool>`. `Wrap` converts the primitive first with
`DataScalarConverter.Convert(primitive, converter.Primitive)`.

- [ ] **RED tests** (`DataValuesTests`, a test type `public readonly record struct TestId(Guid Value);` registered by hand
  in a static constructor of the test class):
  - `Register_Twice_KeepsTheFirst`; `IsRegistered`.
  - `Converter_WrapsRegisteredValues`: `DataScalarConverter.Convert<TestId>(guid)` (via `DataRecordValue.Read` over a
    SQLite reader `SELECT '<guid text>'`) → `new TestId(guid)`; `Convert<TestId?>(DBNull)` → null.
  - `Binder_UnwrapsRegisteredValues`: `SqlQueryResult` with a parameter `Value = new TestId(g)` applied to a
    `SqliteCommand` via `SqlQueryResult.ApplyParameters(command, SqlDialect.SQLite)` → `DbParameter.Value` is `g`.
  - `Binder_PassesUnknownWrappersThrough`: a type with `op_Implicit` to `int` but no registration → the parameter value
    is the wrapper instance (reflection unwrapping is gone).
  - `Builder_UnwrapsSourceValues`: `new LiteDataSqlBuilder().BuildSelect(DataQuery.For<GoldenOrder>(DataQuerySource.Raw($"SELECT * FROM Orders WHERE Note = {new TestId(g)}")).Select(o => o.Id))`
    → the single parameter's value is `g` (unwrapped by `CreateSqlParameter`). Column and predicate roads are tested in
    Task 5, once records can hold value objects.
- [ ] **GREEN** as above. `CreateSqlParameter`: first `if (value is not null && DataValues.TryUnwrap(value, out object? primitive)) value = primitive;`
  (before the enum logic, so a value object wrapping an enum then follows the enum/text rules).
  `SqlParameterBinder.UnwrapValue`: enum → underlying; `DataValues.TryUnwrap` → primitive (then enum again if the
  primitive is an enum); else the value.
- [ ] Public API snapshot (the two types), approve. Commit "Add data values: generated value objects instead of reflected
  conversions (runtime) (System.Data review D3c)".

### Task 4: `DataValueGenerator`

**Files:** new `System.Generators/DataValueGenerator.cs`, `.Parser.cs`, `.Model.cs`, `.Emitter.cs`;
`System.Generators/AnalyzerReleases.Unshipped.md` (XDV001–XDV003); test `System.Generators.Tests/DataValueGeneratorTests.cs`.

Model: `ValueModel(string FullyQualifiedName, string SafeName, string PrimitiveTypeName, string WrapExpression, string ValueProperty, EquatableArray<DiagnosticInfo> Diagnostics)`;
pipeline `ForAttributeWithMetadataName("System.Data.DataValueAttribute", TypeDeclarationSyntax or CompilationUnitSyntax)`
→ `SelectMany` → `.WithTrackingName("DataValueTypes")` → `Collect().Combine(assemblyName)`.

Parser rules (spec Section 1): primitive = parameter type of the single-parameter public constructor, else of a public
static `From`/`Create(T)` returning the type; value property = public readable instance property of the primitive type
(prefer name equal ignoring case to the parameter); primitive must satisfy `DataRecordGenerator`'s `IsScalar` (move
`IsScalar` to `System.Generators/Shared/ColumnTypes.cs` and use it from both generators, excluding `object`, `IntPtr`,
`UIntPtr` for value-object primitives) and must not itself be a `[DataValue]` type; type non-generic, non-abstract,
accessible (`IsSymbolAccessibleWithin`). Diagnostics: XDV001 "'{0}' is a data value but has no single scalar value: it
needs a public constructor (or static From/Create) with one parameter and a public property of that type"; XDV002
"'{0}' wraps '{1}', which is not a column type"; XDV003 "'{0}' cannot be a data value: {1}".

Emitter: one file `DataValues.Registrations.g.cs`:

```csharp
// <auto-generated/>
#nullable enable
namespace System.Data.Generated;

internal static class {AssemblyIdentifier}DataValueRegistrations
{
	[global::System.Runtime.CompilerServices.ModuleInitializer]
	internal static void Register()
	{
		global::System.Data.DataValues.Register<global::App.OrderId, global::System.Guid>(static value => value.Value, static primitive => new global::App.OrderId(primitive), "Value");
	}
}
```

(`global::App.OrderId.From(primitive)` for the factory form; for a class value object the unwrap lambda is
`static value => value.Value` too — null never reaches it, `DataValues` handles null.)

- [ ] **RED tests** (`DataValueGeneratorTests`, same helpers as `DataRecordGeneratorTests`: `Run(source)` with the real
  System.Data reference): `RecordStruct_Registers` (asserts the `Register<global::App.OrderId, global::System.Guid>(…)`
  line and no errors in the output compilation), `FactoryForm_Registers` (`private OrderId(Guid v)` + `public static
  OrderId From(Guid v)`), `AssemblyForm_Registers`, theory `Diagnostics` (XDV001 no ctor; XDV002 wrapping a
  `List<int>`; XDV003 generic), `ValueWrappingValue_Xdv002`, `NoAttribute_NothingEmitted`, `UnchangedInput_IsCached`
  (`DataValueTypes` step Cached/Unchanged after an unrelated tree is added).
- [ ] **GREEN.** Generator as above. `green.sh` → PASS. Commit "Generate data value registrations (System.Data review D3c)".

### Task 5: Value-object columns

**Files:** `System.Data/DataColumnMetadata.cs` (add `Type? ValueType = null` as the last positional parameter),
`System.Generators/DataRecordGenerator.Parser.cs`/`.Model.cs`/`.Emitter.cs`, `System.Data/DataSqlBuilder.Expressions.cs`
(`.Value` member), `System.Data/DataSqlBuilder.Values.cs` (`WriteArgumentSlot` typing), tests
`System.Generators.Tests/DataRecordGeneratorTests.cs`, `System.Data.Tests/ValueObjectColumnTests.cs` (new),
`System.Data.Tests/Golden/GoldenModel.cs`/`GoldenCases.cs`, `System.Data.IntegrationTests/DialectTests.cs`.

Generator: `ColumnModel` gains `string? ValueTypeName, string? WrapExpressionFormat, string? ValueProperty` (null for
plain columns). `ParseColumns`: when `IsScalar` fails, check the property type (unwrapped from `Nullable<T>`) for
`[DataValue]` (attribute on the type symbol) or an `[assembly: DataValue(typeof(T))]` in `compilation.Assembly` or any
`compilation.SourceModule.ReferencedAssemblySymbols`: `Parse` computes, from the compilation, a `HashSet<string>` of the
fully-qualified names declared by the assembly form, and checks the type's own attribute directly (models hold no
symbols). Use the same shape reader as
`DataValueGenerator` (shared helper `System.Generators/Shared/DataValueShape.cs` returning primitive type name, wrap
format, value property, or null). Emission:
- metadata: `new("Prop", "Col", typeof(PRIMITIVE), sqlType, isNullable, isKey, gen, token, canWrite, typeof(global::App.OrderId))`;
- `Read`: `record.Prop = new global::App.OrderId(global::System.Data.DataRecordValue.Read<PRIMITIVE>(reader, c[i]));`
  (inside the existing `!reader.IsDBNull` guard; constructor arguments likewise through `ReadArgument<PRIMITIVE>` then
  wrap, with a null-check branch for a nullable value-object parameter);
- `GetValue`: `0 => (object?)record.Prop.Value` for a struct, `record.Prop?.Value` for a class or `Nullable<T>`
  (`record.Prop is { } v ? v.Value : null` for `Nullable<T>`).

Translator: `WriteMember` — when `member.Expression` is a mapped column member whose `ColumnBinding` has a value type
(`ColumnBinding` gains `Type? ValueType`, filled from `DataColumnMetadata.ValueType`) and `member.Member.Name` equals
`DataValues.ValuePropertyOf(valueType)`, write the column. `WriteArgumentSlot`: when
`DataValues.TryGetPrimitiveType(valueType, out primitive)`, type the parameter as the primitive and set
`ArgumentTransform = arguments => DataValues.TryUnwrap(arguments[slot], out object? p) ? p : arguments[slot]` (compose
with the enum-as-text transform when the primitive is an enum on a text column).

- [ ] **RED generator tests:** `ValueObjectColumn_ReadsAndWritesThePrimitive` (asserts the metadata line with
  `typeof(global::System.Guid)` and `typeof(global::App.OrderId)`, the `Read` wrap line, the `GetValue` unwrap line, no
  errors), `NullableValueObjectColumn`, `ClassValueObjectColumn`, `AssemblyDeclaredValueObjectColumn`,
  `ValueObjectFromReferencedAssembly` (two compilations: a library with `[DataValue]`, an app referencing its image).
- [ ] **RED data tests** (`ValueObjectColumnTests`, records declared in the test project so the generators run):
  `[DataValue] public readonly record struct CustomerKey(int Value);`,
  `[DataRecord][Table("Accounts")] public sealed class Account { [Key] public CustomerKey Id { get; set; } public string Name { get; set; } = ""; public CustomerKey? Parent { get; set; } }`:
  - `ValueObjectKey_RoundTrip_Sqlite`: insert, `QuerySingleAsync(Where(a => a.Id == key))`, update by entity, delete by
    entity on SQLite.
  - `ValueObject_EveryRoad_BindsThePrimitive`: SQL parameters (values) for `a.Id == key`, a captured variable,
    `keys.Contains(a.Id)`, `SqlFunctions.In(a.Id, keys)`, `DataUpdater.SetProperty(a => a.Parent, key)`, a compiled
    `Where(a => a.Id == args.Value)` bound with a key, `a.Id.Value == 5` (column, not member access error) — every
    parameter value is an `int`.
  - `NullableValueObject_RoundTrip`: `Parent = null` inserted, read back null; `Where(a => a.Parent == null)` →
    `IS NULL`.
  - `ServerProjection_WrapsTheValue`: `Select(a => a.Id)` returns `CustomerKey`; `QueryScalarAsync` of `SELECT Id` into
    `CustomerKey`.
- [ ] **GREEN** as above. Public API snapshot (`DataColumnMetadata` gains `ValueType`) → approve.
- [ ] **Golden:** add `ValueOrder` record (`[DataRecord][Table("ValueOrders")]` with `OrderKey Id`, `OrderKey? Parent`)
  and cases `value.eq`, `value.contains`, `value.member`, `value.nullable.null`, `value.insert`, `value.update.bykey`.
  Review, approve; ledger.
- [ ] **Integration:** `DialectTests.ValueObjectKey_RoundTrip` (table `Accounts` with `Id int PRIMARY KEY`, `Name`,
  `Parent int NULL`; insert two, query by key, `Contains`, update by entity, read back). `integration.sh` → PASS.
- [ ] Commit "Map data values as columns (System.Data review D3c)".

### Task 6: `SetValue` on the metadata

**Files:** `System.Data/DataRecordMetadata.cs` (`public abstract void SetValue(T record, int column, object? value)`,
`public abstract void SetValueObject(object record, int column, object? value)` sealed-bridged; value types → the object
form throws `NotSupportedException` as `IncrementVersionObject` does), `System.Generators/DataRecordGenerator.Emitter.cs`,
`.Parser.cs` (XDR005), `AnalyzerReleases.Unshipped.md`; tests `DataRecordGeneratorTests`, `DataRecordMetadataTests`
(hand-written metadata classes in tests gain a `SetValue` override).

Emission: `public override void SetValue(T record, int column, object? value) { switch (column) { case i: record.Prop = global::System.Data.DataRecordValue.Convert<PT>(value); break; … } }`
where `DataRecordValue` gains `public static T Convert<T>(object? value) => DataScalarConverter.Convert<T>(value);` and
a value-object column converts to its primitive then wraps (`new OrderId(DataRecordValue.Convert<Guid>(value))`, null
→ null for nullable). Only generated columns (`Generation != "None"`) get a case; `UnsafeAccessor` columns call
`__Set_Prop`; `Setter == None` columns get XDR005 (warning) — `"'{0}.{1}' is generated by the database but has no
setter: it is not refreshed after writes"` — and no case.

- [ ] **RED:** generator `SetValue_EmitsGeneratedColumnsOnly`, `GetOnlyGeneratedColumn_WarnsXdr005_AndIsSkipped`,
  `InitOnlyGeneratedColumn_UsesTheAccessor`; data `DataRecordMetadataTests.SetValue_ConvertsAndAssigns` (generated
  record with an identity `long` column set from an `int` value).
- [ ] **GREEN**; public API snapshot → approve. Commit "Generate setters for database-generated columns (System.Data
  review D3c)".

### Task 7: Read-back — SQL, dialects, repository

**Files:** new `System.Data/SqlInsertReturning.cs`, `System.Data/SqlUpdateReturning.cs` (with `SqlReturnedColumn`);
delete `System.Data/SqlIdentityInsert.cs`; modify `SqlDialectDefinition.cs` and the five dialects (replace
`WriteInsertWithIdentity` by `WriteInsertReturning`/`WriteUpdateReturning`), `System.Data/IDataSqlBuilder.cs`
(`SqlQueryResult.GeneratedColumns`), `System.Data/DataSqlBuilder.cs` (`BuildInsert`, `BuildInsertWithIdentity`,
`BuildUpdateByKey`), `System.Data/DataRepository.cs` (`InsertAsync(TData)`, `InsertAsync<TIdentity>`, `UpdateAsync(TData)`);
tests `SqlDialectDefinitionTests` (replace the identity tests), `System.Data.Tests/GeneratedColumnReadBackTests.cs`
(new), golden, integration.

**Produces:**

```csharp
public readonly record struct SqlReturnedColumn(string Name, Type ClrType);   // quoted, primitive CLR type

public sealed class SqlInsertReturning
{
	public string Table { get; }                  // quoted
	public string Columns { get; }                // "(a, b)"
	public string Values { get; }                 // "(@p0, @p1)"
	public IReadOnlyList<SqlReturnedColumn> Returned { get; }
	public string? IdentityColumn { get; }        // quoted, when the record has an identity
	public SqlFragment KeyCondition { get; }      // "k1 = @pN AND …" (deferred)
}

public sealed class SqlUpdateReturning
{
	public string Table { get; }
	public SqlFragment Set { get; }               // "a = @p0, v = v + 1"
	public SqlFragment Where { get; }             // key and token match
	public IReadOnlyList<SqlReturnedColumn> Returned { get; }
	public SqlFragment KeyCondition { get; }      // keys only (MySQL re-select)
}

// SqlDialectDefinition
public virtual void WriteInsertReturning(SqlWriter writer, SqlInsertReturning insert);   // default: SQL Server OUTPUT, else NotSupported
public virtual void WriteUpdateReturning(SqlWriter writer, SqlUpdateReturning update);   // default: SQL Server OUTPUT, else NotSupported

// SqlQueryResult
public IReadOnlyList<int>? GeneratedColumns { get; init; }
```

Dialect texts (exact): SQL Server insert `INSERT INTO t (c) OUTPUT INSERTED.[a], INSERTED.[b] VALUES (v)`, update
`UPDATE t SET s OUTPUT INSERTED.[v] WHERE w`; PostgreSQL/SQLite insert `INSERT INTO t (c) VALUES (v) RETURNING "a", "b"`,
update `UPDATE t SET s WHERE w RETURNING "v"`; Oracle insert `… VALUES (v) RETURNING "a", "b" INTO :pN, :pN+1` and update
`UPDATE t SET s WHERE w RETURNING "v" INTO :pN` (output parameters `Direction = Output`, `Type = column.ClrType`);
MySQL insert `INSERT INTO t (c) VALUES (v); SELECT a, b FROM t WHERE <IdentityColumn> = LAST_INSERT_ID()` (or
`WHERE <KeyCondition>` without identity), update `UPDATE t SET s WHERE w; SELECT v FROM t WHERE <KeyCondition> AND ROW_COUNT() > 0`.
The trailing `; ` of today's identity insert is dropped (golden `insert.identity` changes accordingly).

Builder: `BuildInsert(entity)`: when the record has generated columns, `Definition.WriteInsertReturning` with the
generated columns in metadata order, `GeneratedColumns = [their indexes]`; else today's text. `BuildInsertWithIdentity`
= `BuildInsert` but throws today's `InvalidOperationException` when the record has no identity. `BuildUpdateByKey`:
returned = computed + row-version columns; when none, today's text; else `WriteUpdateReturning`.

Repository: a private `ApplyGeneratedAsync(DbCommand command, SqlQueryResult result, TData entity, DataCommandContext context, bool update, CancellationToken)`:
with output parameters → `ExecuteNonQueryInterceptedAsync`; `affected == 0` on update → `DBConcurrencyException`
(message as today); then for each output parameter in order `metadata.SetValue(entity, GeneratedColumns[i], param.Value)`;
otherwise `ExecuteInterceptedAsync(..., c => c.ExecuteReaderAsync(t), _ => null)` (context `Reader`), read
`NextResultAsync` past a MySQL statement without rows until a result set with fields, `ReadAsync`; no row → on update
`DBConcurrencyException`, on insert `InvalidOperationException("The insert into '{T}' returned no row.")`; else
`SetValue(entity, GeneratedColumns[i], reader.GetValue(i))` (DBNull → null). `InsertAsync(TData)` returns 1 in the
read-back path. `UpdateAsync(TData)`: read-back path replaces `ExecuteByKeyAsync` when `GeneratedColumns` is set; the
`[ConcurrencyCheck]` increment stays after success. `InsertAsync<TIdentity>`: same statement; returns
`DataScalarConverter.Convert<TIdentity>(metadata.GetValue(entity, identityIndex))` after applying.

- [ ] **RED tests** (`GeneratedColumnReadBackTests`, SQLite, record
  `[DataRecord][Table("Stamped")] public sealed class Stamped { [Key][DatabaseGenerated(DatabaseGeneratedOption.Identity)] public int Id { get; set; } public string Name { get; set; } = ""; [ConcurrencyCheck] public int Version { get; set; } [DatabaseGenerated(DatabaseGeneratedOption.Computed)] public string Upper { get; set; } = ""; }`
  over `CREATE TABLE Stamped (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, Version INTEGER NOT NULL, Upper TEXT GENERATED ALWAYS AS (upper(Name)) STORED)`
  — SQLite's `RETURNING` reports stored generated columns; a trigger-maintained column would not be reported, so none is
  used):
  - `Insert_ReadsIdentityAndComputed`: after `InsertAsync(entity)`, `entity.Id > 0` and `entity.Upper == "A"`.
  - `Update_ReadsComputed`: rename to `"b"`, `UpdateAsync(entity)` → `entity.Upper == "B"`; a second `UpdateAsync`
    succeeds.
  - `UpdateStale_Throws_AndLeavesTheEntity`: a second copy updated first → `DBConcurrencyException`; the stale copy's
    `Upper` unchanged.
  - `InsertWithIdentity_SetsTheEntity`: `InsertAsync<long>(entity)` returns the id and `entity.Id` equals it.
  - `NoGeneratedColumns_SqlUnchanged`: `BuildInsert` of `GoldenCustomer` equals today's text (golden guard).
  - Text tests per dialect for `WriteInsertReturning`/`WriteUpdateReturning` (the table above), MySQL including
    `ROW_COUNT() > 0`, Oracle output parameters with their CLR types.
- [ ] **GREEN** as above; the Oracle/MySQL/PostgreSQL/SQL Server/SQLite dialect overrides replace their
  `WriteInsertWithIdentity`.
- [ ] **Golden:** changed `insert.identity`, `insert` and `update.bykey` on `GoldenOrder` (it has an identity), no change
  on records without generated columns; review, approve, ledger.
- [ ] **Integration:** `DialectTests.GeneratedColumns_InsertUpdateUpdate`: SQL Server table with `rowversion` + identity,
  PostgreSQL and MySQL with an identity and a generated column (`GENERATED ALWAYS AS (upper(Name)) STORED`); insert,
  update, update again (no exception), and a stale copy throws. Also `IndexOfEmpty_IsZero` executed.
  `integration.sh` → PASS.
- [ ] Public API snapshot (new types, removed `SqlIdentityInsert` and `WriteInsertWithIdentity`, `GeneratedColumns`) →
  approve. Commit "Read database-generated columns back after inserts and updates (System.Data review D3c)".

### Task 8: Mapper fixes (spec Section 4, items 1–4)

**Files:** `System.Data/DataSqlMapper.cs`, `System.Data/SelectorCompiler.cs`, `System.Data/README.md` (duplicate
columns); tests `System.Data.Tests/SelectorCacheTests.cs`, `System.Data.Tests/DataSqlMapperRulesTests.cs`.

- [ ] **RED:**
  - `SelectorCacheTests.ReusedSelector_IsNotRewalked`: read a new internal static counter `SelectorCompiler.ShapeBuilds`
    (incremented in `SelectorShape.Create`) — executing the same `DataQuery` twice builds the shape once.
  - `SelectorCacheTests.OtherParameterType_GetsItsOwnEntry`: two queries over different `TData` with a selector whose
    parameter type is a shared base type and same `TResult` → both execute (no `InvalidCastException`).
  - `DataSqlMapperRulesTests.ServerProjection_ChecksTheRecordOncePerReader`: an internal counter
    `DataSqlMapper.RecordChecks` equals 1 after a 3-row server projection to a non-record DTO.
  - `DataSqlMapperRulesTests.DuplicateColumns_BindTheFirst` (behaviour pin; passes today — record so).
- [ ] **GREEN:** `ReaderPlans` caches `IsRecord(Type)` per reader (a `Dictionary<Type, bool>` cleared by `EnsureShape`);
  `SelectorCompiler` keeps `ConditionalWeakTable<LambdaExpression, object>` per kind mapping a selector instance to its
  compiled delegate+constants (valid because a lambda instance is immutable and its constants are part of it); client
  key `(shape, Kind.Client, typeof(TResult), typeof(TData))`.
- [ ] README: "Duplicate result columns: the first occurrence binds." Commit "Cache per selector instance and per reader
  in the mapper (System.Data review D3c)".

### Task 9: Generator fixes (spec Section 4, items 5–7)

**Files:** `System.Generators/DataRecordGenerator.Parser.cs`/`.Emitter.cs`, `System.Generators/Shared/Identifiers.cs`
(new: the single `SafeIdentifier` used by all emitters, escaping `_` as `__` and other non-identifier characters as `_`,
leading digit prefixed), `System.Generators/HandlerSourceGenerator.cs`, `System.Generators/ServiceRegistrationGenerator.cs`,
`AnalyzerReleases.Unshipped.md` (XDR006); tests `DataRecordGeneratorTests`, `HandlerSourceGeneratorTests`,
`ServiceRegistrationGeneratorTests`.

- [ ] **RED tests:** `TwoPropertiesOneColumn_Xdr006`; `VerbatimPropertyName_Compiles` (`public int @class { get; set; }`);
  `ObsoleteProperty_NoWarningInGeneratedCode` (output compilation has no CS0612/CS0618 from generated files);
  `RefStructConstructor_IsSkipped` (a `Span<int>` constructor ignored, parameterless used);
  `StructWithUnsatisfiedRequired_Xdr003`; `NotMappedNewProperty_HidesTheBase` (base `Code` not in the columns);
  `SafeNames_DoNotCollide` (`A.B_C` and `A_B.C` both records → no CS0101); `HandlerGenerator_WithoutContracts_EmitsNothing`
  and `ServiceGenerator_WithoutContracts_EmitsNothing` (a compilation with a class implementing a same-named interface
  outside `System.Handlers`/`System.Composition` → no generated source, and the service generator's
  `KnownTypes` built once per compilation — assert via its tracking step count or simply no output).
- [ ] **GREEN:**
  - XDR006 (error) "'{0}.{1}' and '{0}.{2}' both map to column '{3}'" in `ParseColumns` (OrdinalIgnoreCase over column
    names).
  - Emit identifiers through `SymbolDisplay` escaping (`@` when `SyntaxFacts.GetKeywordKind(name) != None`).
  - `#pragma warning disable CS0612, CS0618` after `#nullable enable` in every generated record file.
  - Skip constructors with a `ref struct` (`IsRefLikeType`) or pointer parameter.
  - Struct records: a `required` member not set by the chosen constructor → XDR003 reason "a struct with required
    members needs a constructor marked [SetsRequiredMembers]".
  - `[NotMapped]`: add the name to `names` before excluding, so a `[NotMapped] new` hides the base.
  - Shared `Identifiers.Safe` replaces `SafeIdentifier`/`Identifier` in the record, value and registration emitters.
  - `HandlerSourceGenerator`: combine the syntax provider with `CompilationProvider.Select(c => c.GetTypeByMetadataName("System.Handlers.IRequestHandler`1") is not null ...)`
    (any contract present) and emit nothing when false; `ServiceRegistrationGenerator`: build `KnownTypes` once from
    `CompilationProvider` and return from `Execute` before `DiscoverReferenced` when all five contracts are null.
- [ ] `green.sh` → PASS. Commit "Harden the data record generator; gate the service and handler generators (System.Data
  review D3c)".

### Task 10: Documentation and the AOT probe

- [ ] `System.Data/README.md`: section "Value objects" (declaration, shape rules, XDV001–003, columns, queries,
  results, the `op_Implicit` migration); "Update and delete by entity" (read-back per dialect, XDR005, known SQL Server
  trigger limit, the in-memory version increment not undone by a rollback); "Main Types" (DataValue, DataValues).
- [ ] `System.Generators/README.md`: XDV001–003, XDR005, XDR006.
- [ ] BREAKING-CHANGES `## 10.1.0`: one entry per row of the spec's table (Before/After, **Why**, **Migration**).
- [ ] MIGRATION: rows for `op_Implicit` wrappers → `[DataValue]`; `WriteInsertWithIdentity` → returning hooks; `IsZero`
  → `IsLiteralZero`; reversed string tests; XDR005/XDR006.
- [ ] CHANGELOG `### Xpandables.Data — System.Data review (D3c)`.
- [ ] ARCHITECTURE.md: value objects in the "Generated Metadata" diagram (`DataValues ◀── DataScalarConverter,
  SqlParameterBinder, DataSqlBuilder`).
- [ ] D3a spec wording fix (§2: an absent constructor parameter → the constructor is skipped).
- [ ] Flow probe: add `[DataValue] public readonly record struct DocKey(int Value);`, make `Doc.Id` a `DocKey`, add
  `[DatabaseGenerated(DatabaseGeneratedOption.Computed)] public string Upper { get; set; } = "";` with the SQLite column
  `Upper TEXT GENERATED ALWAYS AS (upper(Title)) STORED`; assert after insert `doc.Upper == "ONE"`.
- [ ] readme-check snippets compile. Commit "Document value objects and generated-column read-back (System.Data review
  D3c)".

### Task 11: Final verification and review

- [ ] `green.sh`, `integration.sh`, `flow.sh` (0 IL warnings, run OK), System.Data.Benchmarks build with 0 warnings.
- [ ] `grep -rn "op_Implicit\|UnconditionalSuppressMessage" System.Data/SqlParameterBinder.cs` → only the TVP and
  BindByName suppressions remain (the unwrapper's is gone).
- [ ] Final review on the most capable model (brief: spec, plan, Review Focus, ledger rulings, read-only rules), fix
  pass, ledger, memory update, finishing-a-development-branch.
