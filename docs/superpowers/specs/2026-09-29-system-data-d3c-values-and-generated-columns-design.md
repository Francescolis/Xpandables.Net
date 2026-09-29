# System.Data (Xpandables.Data) review, part D3c — value objects, generated columns, mapping follow-ups — design

Date: 2026-09-29 · Branch: `review/system-data-d3c` · Target version: **10.1.0** (Xpandables.Data, still unreleased)

## Goal

Fifth System.Data sub-review: D1 correctness, D2 infrastructure, D3a generated mapping, D3b SQL builder architecture (all
merged), **D3c value objects, generated columns and mapping follow-ups (this spec)**, then D3d (infrastructure
follow-ups).

After D3c:

- a value object (`[DataValue] record struct OrderId(Guid Value)`) is a first-class column type: read, written,
  compared and passed as a parameter through generated code, with no reflection;
- `InsertAsync(entity)` and `UpdateAsync(entity)` read the database-generated columns back into the entity in the same
  round trip, so an entity with a row version can be inserted, then updated, then updated again;
- the translator's remaining wrong-result shapes found by the D3b review throw or are exact;
- the D3a and D3b deferred minors on the mapper, the generators and the dialect API are closed.

## Ground rules

- Public NuGet package: no public API removed for lack of in-repo usage; breaking changes allowed and documented in
  `BREAKING-CHANGES.md` `## 10.1.0`, `MIGRATION.md` and `CHANGELOG.md`.
- Other libraries are never edited; their breakages go to `docs/superpowers/pending-adjustments.md`. System.Generators
  is edited: it hosts the new generation.
- AOT by generation, no reflection fallback, no feature switch. The reflection `op_Implicit` unwrapper and its
  `[UnconditionalSuppressMessage]` are removed; nothing new may carry `[RequiresUnreferencedCode]`,
  `[RequiresDynamicCode]` or a trimming suppression.
- "Green" = System.Data and System.Generators build in Release with 0 warnings; System.Data.Tests and
  System.Generators.Tests pass, the public-API snapshot included; System.Data.IntegrationTests pass (PostgreSQL, MySQL,
  SQL Server); the AOT flow check (`flow.sh`) publishes with 0 IL warnings and runs correctly.
- Builds and tests run in the official .NET SDK container. Every behaviour change is pinned by a test run RED first. The
  golden SQL corpus (`System.Data.Tests/Golden`) changes only where a task says so.
- Execution: inline (executing-plans), one final whole-branch review on the most capable model.

## Decisions (owner, 2026-09-29)

| # | Question | Decision |
|---|---|---|
| C1 | Value objects | First-class columns: read, written, compared and bound as parameters; the reflection unwrapper goes. |
| C2 | Recognition | A `[DataValue]` marker on the type, or `[assembly: DataValue(typeof(T))]` for a type one does not own. |
| C3 | Read-back | After `InsertAsync(entity)` and `UpdateAsync(entity)`, every generated column is read back, in the same round trip. |
| C4 | Minors | D1, D3a and D3b minors, and the D2 minors — split by subsystem (C5). |
| C5 | Split | D3c = mapping and generation (this spec). D3d = infrastructure: paged total, transactions, interceptors, telemetry, container coverage (D1 and D2 minors). |

## Section 1 — Value objects

**Declaration.**

```csharp
[DataValue] public readonly record struct OrderId(Guid Value);
[assembly: DataValue(typeof(Email))]   // a type one does not own
```

`DataValueAttribute` (public, sealed) targets class, struct and assembly (`AllowMultiple` for the assembly form), with
the constructors `DataValueAttribute()` and `DataValueAttribute(Type valueType)`, mirroring `DataRecordAttribute`.

**Shape.** A value object has one scalar value, its *primitive*:

- the primitive is the parameter type of a public constructor with one parameter, or else of a public static method
  named `From` or `Create` with one parameter returning the type;
- the value is read back through a public readable instance property of the primitive type (a property named like the
  parameter, ignoring case, wins when several match);
- the primitive is a column type: the types `DataRecordGenerator` accepts as scalars (primitives, `string`, `decimal`,
  `Guid`, `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan`, `byte[]`, enums); a value object wrapping
  another value object is refused;
- the type is non-generic, non-abstract, and accessible to generated code (public or internal).

Build errors: XDV001 (no single-value shape), XDV002 (primitive is not a column type), XDV003 (type not supported:
generic, abstract, inaccessible).

**Registration.** A new `DataValueGenerator` (Parser/Model/Emitter, gated on the attribute) emits, in the assembly that
declares `[DataValue]` (or `[assembly: DataValue(typeof(T))]`), a module initializer calling

```csharp
public static class DataValues
{
	public static void Register<TValue, TPrimitive>(Func<TValue, TPrimitive> unwrap, Func<TPrimitive, TValue> wrap);
	public static bool IsRegistered(Type valueType);
	// internal: TryUnwrap(object value, out object? primitive), Wrap(object? primitive, Type valueType),
	//           TryGetPrimitiveType(Type valueType, out Type primitive)
}
```

Registering a type twice keeps the first registration (two assemblies may both declare a third-party type).

**Columns.** `DataRecordGenerator` accepts a property whose type — or `Nullable<T>` of it — is a value object (known from
the attribute on the type symbol, or from an `[assembly: DataValue(typeof(T))]` in the compilation or a referenced
assembly):

- `DataColumnMetadata.ClrType` is the primitive (so parameter typing and the enum/text rules keep working); a new
  `Type? ValueType` holds the declared value-object type (`null` for other columns);
- the generated reader wraps directly: `new OrderId(DataRecordValue.Read<Guid>(reader, ordinal))` (or `From`/`Create`);
  a NULL column gives `null` for a nullable value object and an `InvalidCastException` for a non-nullable one, as for
  other non-nullable columns;
- `GetValue` returns the primitive (or `null`);
- a value-object key is supported; a `[ConcurrencyCheck]` version stays `int`/`long` (XDR004).

**Queries.**

- `CreateSqlParameter` unwraps a registered value object, so `o.CustomerId == id`, `ids.Contains(o.CustomerId)`,
  `SqlFunctions.In/InTable/InArray` and updater constants bind the primitive, and `SqlQueryResult` shows it;
- `o.CustomerId.Value` (the value property of a value-object column) translates to the column;
- a compiled-query argument slot of a value-object type is typed as its primitive and unwrapped at bind;
- operators a value object defines (`<`, `>`, …) are not translated: they throw `NotSupportedException` (compare
  `.Value`).

**Results.** `DataScalarConverter.Convert` wraps a primitive when the target type is a registered value object:
`QueryScalarAsync<OrderId>`, server projections (`Select(o => o.CustomerId)`), and the constructor or property binding
of result records all go through it.

**Binder.** `SqlParameterBinder.UnwrapValue` converts an enum to its underlying type, then a registered value object to
its primitive; any other value passes through unchanged (provider type handlers keep working). `BuildUnwrapper`, the
reflection over `op_Implicit` and its `[UnconditionalSuppressMessage]` are removed.

## Section 2 — Generated columns read back

**Which columns.** After `InsertAsync(entity)`: every generated column — `[DatabaseGenerated(Identity)]`,
`[DatabaseGenerated(Computed)]`, `[Timestamp]`. After `UpdateAsync(entity)`: the computed columns and the `[Timestamp]`
row version (an identity never changes). A `[ConcurrencyCheck]` `int`/`long` version is still incremented in the SQL
and on the entity, as today. A record with no generated column gets today's SQL. `InsertAsync(IEnumerable<TData>)`,
`UpdateAsync(query, updater)` and `DeleteAsync(...)` read nothing back.

**Setting them.** `DataRecordMetadata<T>` gains `public abstract void SetValue(T record, int column, object? value)`
(and `SetValueObject` on the non-generic base), generated: it converts through `DataScalarConverter` (which wraps value
objects) and assigns; an `init` accessor is called through `UnsafeAccessor`. A generated column without any setter gets
the build warning XDR005 ("'{0}.{1}' is generated by the database but has no setter: it is not refreshed after
writes"); its `SetValue` does nothing.

**SQL** (same round trip):

| Dialect | Insert | Update |
|---|---|---|
| SQL Server | `INSERT INTO t (…) OUTPUT INSERTED.[a], INSERTED.[b] VALUES (…)` | `UPDATE t SET … OUTPUT INSERTED.[v] WHERE …` |
| PostgreSQL, SQLite | `INSERT … VALUES (…) RETURNING "a", "b"` | `UPDATE … WHERE … RETURNING "v"` |
| Oracle | `INSERT … VALUES (…) RETURNING "a", "b" INTO :p9, :p10` (output parameters) | `UPDATE … WHERE … RETURNING "v" INTO :p7` |
| MySQL | `INSERT …; SELECT a, b FROM t WHERE <identity> = LAST_INSERT_ID()` (by key without an identity) | `UPDATE … WHERE …; SELECT v FROM t WHERE <keys> AND ROW_COUNT() > 0` |

**Dialect hooks.** `SqlDialectDefinition.WriteInsertWithIdentity` and `SqlIdentityInsert` are replaced by

```csharp
public virtual void WriteInsertReturning(SqlWriter writer, SqlInsertReturning insert);
public virtual void WriteUpdateReturning(SqlWriter writer, SqlUpdateReturning update);

public sealed class SqlInsertReturning   // Table, Columns, Values (text), Returned, IdentityColumn (quoted or null), KeyCondition (SqlFragment)
public sealed class SqlUpdateReturning   // Table, SetClause (SqlFragment), WhereClause (SqlFragment), Returned, KeyCondition (SqlFragment)
public readonly record struct SqlReturnedColumn(string Name, Type ClrType);   // quoted name, primitive type
```

The key condition is a deferred fragment: its parameters exist only when a dialect writes it (MySQL). The defaults
write the SQL Server form, and throw `NotSupportedException` for another `SqlDialect` that does not override them (as
`WriteInsertWithIdentity` did).

**Result.** `SqlQueryResult` gains `IReadOnlyList<int>? GeneratedColumns`: the metadata indexes of the returned
columns, in order. `BuildInsert`, `BuildUpdateByKey` and `BuildInsertWithIdentity` fill it; `BuildInsertWithIdentity`
returns the same statement as `BuildInsert` (its identity is one of the generated columns).

**Repository.** When `GeneratedColumns` is set, `InsertAsync(entity)`/`UpdateAsync(entity)` read the first row (or,
when the parameters include output parameters, run `ExecuteNonQuery` and read them in order) and call `SetValue` for
each column. For an update, no row returned (or 0 rows affected with output parameters) throws the existing
`DBConcurrencyException`. `InsertAsync<TIdentity>(entity)` keeps its signature, returns the identity and sets every
generated column on the entity.

**Known limit.** SQL Server rejects `OUTPUT` without `INTO` on a table with an enabled trigger (already true of the
identity insert). The README names it.

## Section 3 — SQL and translator fixes

1. A string test whose receiver is a constant or a captured value and whose argument is a column
   (`"abc".Contains(o.Code)`, `StartsWith`, `EndsWith`) throws `NotSupportedException`; today it is silently translated
   as the reverse test.
2. `IndexOf("")` with an empty constant is written as the literal `0` on every dialect (C#'s answer).
3. Oracle: `Length` is `COALESCE(LENGTH(x), 0)`, so `Length == 0` matches the rows stored as `''`.
4. Oracle: an empty string in a set (`Contains`, `SqlFunctions.In`) is split out and tested with `IS NULL`, like a
   `null`.
5. A member read of a null captured object during constant evaluation throws `InvalidOperationException` naming the
   expression, the `NullReferenceException` as its inner exception.
6. `Page(pageIndex, pageSize)` multiplies with overflow checking: `ArgumentOutOfRangeException` for literals,
   `OverflowException` at bind for argument slots.
7. `SqlWriter` keeps completed fragments in completion order and discards from the tail: folding thousands of terms
   stays linear (pinned by an internal operation counter).
8. Dialect API (unreleased, so changed now): `SqlFragment.IsZero` is renamed `IsLiteralZero`;
   `SqlValueSet.CreateParameter(string name, object? value)` is public; `SqlWriter` gains a public constructor
   `SqlWriter(SqlDialectDefinition definition)` and a public `SqlFragment Literal(string text)`, for testing a hook; the
   unused internal constructor is removed.
9. `SqlServerDialect.WritePaging` writes a `take` without a `skip` (`OFFSET 0 ROWS FETCH NEXT … ROWS ONLY`, with
   `ORDER BY (SELECT NULL)` when unordered), so a subclass turning `LimitBeforeColumns` off keeps its limit; the built-in
   SQL is unchanged.
10. ARCHITECTURE.md: the column list is cut and rewritten once (still linear).

## Section 4 — Mapping and generator fixes

1. The mapper decides once per reader whether a server projection's result type is a data record (no per-row
   `DataRecords.TryGet`).
2. A `ConditionalWeakTable` keyed by the selector instance in front of the selector-shape cache: a query reused across
   executions is not re-walked.
3. The client-projection cache key includes `typeof(TData)`.
4. Duplicate result columns bind the first occurrence (kept); the README says so.
5. XDR006 (error): two properties of a record map to the same column name.
6. `DataRecordGenerator` edges: verbatim identifiers emitted with `@`; `#pragma warning disable CS0612, CS0618` in the
   generated file; constructors with `ref struct` or pointer parameters skipped; a struct with `required` members no
   chosen constructor sets reports XDR003 with that reason; a `[NotMapped] new` property hides the base property; hint
   names escape `_` so `A.B_C` and `A_B.C` cannot collide.
7. `ServiceRegistrationGenerator` and `HandlerSourceGenerator` return early when their contract types are absent.
8. Docs: the in-memory version increment is not undone by a later rollback (README); the D3a spec's wording about an
   absent constructor parameter is corrected (the constructor is skipped).

## Section 5 — Tests and documentation

- Golden corpus: new cases for value-object columns and predicates, insert/update read-back (every dialect), and each
  Section 3 fix; the plan lists every changed case.
- Integration (PostgreSQL, MySQL, SQL Server): value-object key and column round trip; `Contains` over value objects;
  insert → update → update with a SQL Server `rowversion` and a computed column on PostgreSQL and MySQL; `IndexOf("")`.
- SQLite execution in the unit tests for read-back and value objects; Oracle by SQL text.
- Generators: XDV001–003, XDR005, XDR006, each Section 4 edge, `DataValueGenerator` output and incremental caching,
  gating of the service and handler generators.
- AOT: the flow probe gains a `[DataValue]` key and a generated column, published with 0 IL warnings and run.
- Documentation: System.Data/README.md (value objects, read-back, known limit, duplicate columns, version increment),
  System.Generators/README.md (new diagnostics), BREAKING-CHANGES.md, MIGRATION.md, CHANGELOG.md
  (`### Xpandables.Data — System.Data review (D3c)`), ARCHITECTURE.md.

## Breaking changes (documented)

| Change | Replacement |
|---|---|
| A wrapper value is no longer unwrapped through `op_Implicit` | Mark the type `[DataValue]` (or `[assembly: DataValue(typeof(T))]`) |
| `DataColumnMetadata` gains `ValueType`; `ClrType` is the primitive for a value-object column | Read `ValueType` for the declared type |
| `SqlIdentityInsert`, `SqlDialectDefinition.WriteInsertWithIdentity` | `SqlInsertReturning`/`SqlUpdateReturning`, `WriteInsertReturning`/`WriteUpdateReturning` |
| `SqlFragment.IsZero` | `IsLiteralZero` |
| `InsertAsync(entity)`/`UpdateAsync(entity)` modify the entity's generated columns | Intended; copy the entity first to keep the old values |
| `"abc".Contains(o.Code)` (reversed string test) throws | `o.Code.Contains("abc")` for the column test, `SqlFunctions.Like` for a pattern |
| New build diagnostics XDR005 (warning), XDR006 and XDV001–003 (errors) | Give the generated column a setter; rename one of the two properties; fix the value-object shape |

## Out of scope (D3d)

- the paged total cached as unknown when pagination is requested between the reader opening and its first row;
- D1: a throwing `RollbackAsync` in a batch insert replacing the original exception; an interceptor's
  `OperationCanceledException` traced as an error; container coverage for paged `COUNT(*) OVER()`, `EXISTS`, joins and
  compiled null slots;
- D2: M1 savepoint under `TransactionScope`, M3 flat interceptor registration losing telemetry options, M4
  `HasActiveTransaction` inside an ambient transaction, M5 participant rollback after its outer transaction completed,
  M6 rollback failure masking the rollback-only message, M7 reader span timing, M8 telemetry listener throwing, M9
  savepoint name length, M12 connection-string normalisation docs, M13 spec wording.
