# System.Data on SQL Server: repository performance, findings and resolution plan

Measured with `System.Data.Benchmarks/SqlServer` (BenchmarkDotNet 0.15.8, .NET 10, Docker linux-x64, SQL Server 2022 in
a sibling container on the same Docker network, one launch). Each process goes through `IDataRepository<T>` or
`IDataUnitOfWork` in a scope of its own, as a request runs. It is compared with the same statement written by hand on
Microsoft.Data.SqlClient: a pooled connection, the same columns bound as parameters, ordinal typed reads. Both sides send
the same number of commands. The database runs with `DELAYED_DURABILITY = FORCED`, so a write measures the statement and
not the container's disk; without it every write cost 5 to 6 ms on both sides, with up to 1.5 ms of noise. Reports:
`.superpowers/sdd/data-benchmarks/baseline-SqlServerReadBenchmarks.md`, `writes-SqlServerWriteBenchmarks.md`,
`anatomy-SqlServerAnatomyBenchmarks.md`, `map-SqlServerAnatomyBenchmarks.md`. Script:
`.superpowers/sdd/data-benchmarks/bench.sh`.

## Measurements

### Reads (1,000 orders, 8 columns)

| | By hand | Repository | Compiled query |
|---|---|---|---|
| By key | 309 µs, 7.3 KB | 349 µs (+13%), 16.6 KB | 335 µs (+9%), 11.2 KB |
| Page of 20, projected | 457 µs, 7.6 KB | 482 µs (+6%), 21.8 KB | 450 µs (equal), 12.3 KB |
| Count | 401 µs, 5.6 KB | 422 µs (+5%), 10.5 KB | |
| All 1,000 rows | 813 µs, 253 KB | **1,174 µs (+44%), 368 KB** | |

### Writes

| | By hand | Repository |
|---|---|---|
| Insert one | 387 µs, 6.5 KB | 400 µs (+3%), 12.8 KB |
| Insert returning the identity | 383 µs, 6.3 KB | 393 µs (+2%), 10.5 KB |
| Update by key (updater) | 363 µs, 5.0 KB | 400 µs (+10%), 12.6 KB |
| Update the entity | 374 µs, 6.4 KB | 406 µs (+8%), 12.5 KB |
| Delete by key | 354 µs, 4.5 KB | 382 µs (+8%), 9.3 KB |
| Transaction: insert, update, commit | 1,149 µs, 9.7 KB | 1,214 µs (+6%), 22.8 KB |
| Insert 100 rows | 10.1 ms, 319 KB | 10.5 ms (+4%), **613 KB** |

## Anatomy (`SqlServerAnatomyBenchmarks`)

| Step | Time | Allocated |
|---|---|---|
| 1,000 rows of one `SqlDataReader`, read by hand | | 259 KB |
| The same rows, mapped by `DataSqlMapper` | | 372 KB |
| The same rows, through `IDataRepository<T>.QueryAsync` | | 377 KB |
| 1,000 rows of an in-memory reader, mapped by hand | 190 µs | 180 KB |
| The same rows, mapped by `DataSqlMapper` | 325 µs | 181 KB |
| A command by key, by hand, repeated on one connection | | 6.3 KB per command |
| A compiled query by key through the repository, repeated in one scope | | 9.9 KB per command |
| A scope and `IDataRepository<Order>` resolved | 0.7 µs | 888 B |
| `BuildSelect` by key, from an expression | 5.0 µs | 5.6 KB |
| `BuildSelect` by key, compiled and bound | 1.8 µs | 3.8 KB |
| `BuildUpdate` by key, from an expression and an updater | 6.2 µs | 6.4 KB |
| `BuildInsert`, one entity | 1.8 µs | 4.8 KB |
| `BuildInsertBatch`, 100 entities | **166 µs** | **386 KB** |
| 8 parameters bound by hand (`AddWithValue`) | 0.44 µs | 1.9 KB |
| 8 parameters bound by `SqlParameterBinder` | 0.79 µs | 1.9 KB |

The timings of the database rows of this table were too noisy in the anatomy run (standard deviation up to 30%, the
host was busy) and are left out; their allocations are exact. What the numbers are made of:

- **Rows.** The mapper accounts for all the extra memory of a read: +113 B per row, which is the four value-typed columns
  of the row boxed (Guid 32 B, int 24 B, decimal 32 B, DateTime 24 B). The repository's own pipeline adds 5 KB per query.
  Without the network, the mapper costs 0.135 µs more per row than typed reads, from work repeated on every row.
- **Fixed cost of an operation.** About 3.6 KB more than by hand per command, in one scope: the reader plans, the command
  observation, closures, three nested async iterators. The scope and its repository are 0.7 µs.
- **Expression queries.** Translation costs 3.2 µs and 1.7 KB more than a compiled query. A compiled query still costs
  1.8 µs and 3.8 KB to bind and build per call.
- **Batch insert.** Building the statement for 100 rows takes 166 µs and 386 KB before anything is sent. The 10 ms of
  the insert itself are SQL Server's (the statement written by hand costs the same): not a library finding.

## Findings

| # | Process | Finding | Measured cost |
|---|---|---|---|
| F1 | Every read | The generated row reader reads every column with `DataRecordValue.Read<T>`: `reader.GetValue(ordinal)` (a box for a value type), then `DataScalarConverter.Convert<T>` (`DataRecordValue.cs:40-44`, emitted by `DataRecordGenerator.Emitter.cs:200-205`) | 112 B per row of 4 value-typed columns; most of the +361 µs on 1,000 rows |
| F2 | Every read | `DataSqlMapper.MapToResult` repeats per row what is fixed for a reader: a `ConditionalWeakTable` lookup (`DataSqlMapper.cs:65`), `EnsureShape` comparing every column name (`:66`, `:180-197`), `ScalarTypes.IsScalar` with two `ConcurrentDictionary` lookups (`:73`, `DataValues.cs:100-120`), a tuple-keyed plan lookup (`:133`, `:227-236`), a generic interface call per row (`DataRepository.cs:144`) | 0.135 µs per row |
| F3 | Every read | Per reader: a new `ReaderPlans` with six dictionaries, a weak-table entry and a names array (`DataSqlMapper.cs:165-173`, `:199`), a `DataRecordPlan` with a dictionary and two arrays (`DataRecordPlan.cs:57-70`) | most of the 3.6 KB per command, on every single-row read |
| F4 | Every command | Three nested async iterators per query (`DataRepository.cs:120`, `:133`, `:153`), a `CommandObservation`, two capturing `NotifyAsync` closures (`:1019`, `:1022`, `:1062`), a `ReaderClosing` (`:164`), the map closure (`:144`), `async ValueTask` layers boxed on real I/O (`:970`, `:997`, `:1016`) | the rest of the 3.6 KB per command |
| F5 | Expression queries | `ContainsParameter` stores, for every node of every new tree, a weak-table entry (a GC handle), a `StrongBox` and a closure in a static table (`DataSqlBuilder.Values.cs:217-260`); the same node is evaluated as a constant up to three times and a captured value read twice (`DataSqlBuilder.Expressions.cs:43`, `:113`, `:176`, `:472`; `Values.cs:197-213`); `QuoteIdentifier` allocates on every column of every statement (`SqlServerDialect.cs:48-56`); the column list is written, cut and replaced (`DataSqlBuilder.cs:519-521`); bindings build a list, a hash set and dictionaries per statement (`DataSqlBuilder.Bindings.cs:115-116`, `:141`) | 5.0 µs and 5.6 KB for a select by key; 6.2 µs for an update |
| F6 | Compiled queries | Per call: an `object?[]` and a `BoundDataQuery` (`CompiledDataQuery.cs:108`, `:276`), a capturing lambda on a plan cache hit (`:111`), another in `Plan.Select`/`Count`/`Delete` (`:184-190`), a new `SqlParameter[]` with a `with` copy per argument (`:140-171`); an update is rebuilt from scratch (`:122-134`) | 1.8 µs and 3.8 KB for a select by key |
| F7 | Batch insert | The writer's parameter list starts empty and grows to 1,024 slots of an 88-byte struct, a large-object-heap array (`SqlWriter.cs:60`); a closure per value (`DataSqlBuilder.cs:771`); two name strings per parameter (`SqlWriter.cs:231`, `:239`); a `string[]` per row and each row's text built twice (`DataSqlBuilder.cs:764-775`); the column list rendered again on every call (`:760-761`) | 166 µs and 386 KB for 100 rows |
| F8 | Every write | `SqlParameterBinder.Apply` enumerates the parameters through the interface (a boxed enumerator) and copies each 88-byte struct (`SqlParameterBinder.cs:52`); `CreateSqlParameter` makes two dictionary lookups per value (`DataSqlBuilder.Values.cs:77`) | 0.79 µs against 0.44 µs for 8 parameters |
| F9 | Identity insert | On SQL Server the read-back statement writes a match-by-key fragment it never uses and allocates a `SqlInsertReturning` for it (`DataSqlBuilder.cs:234-240`); the identity column is searched twice (`:221`, `:250`); the read-back opens a reader and walks the result sets for one value (`DataRepository.cs:844-923`) | about 4 KB per insert |
| F10 | Every scope | A `SemaphoreSlim` per connection scope, used only while opening (`DataConnectionScope.cs:42`); per unit of work a `ConcurrentDictionary` and a `Lock` (`DataUnitOfWork.cs:48-49`), and a snapshot of its values on disposal (`:282`) | part of 888 B per scope; 13 KB more than by hand for a transaction |
| F11 | SQL building | Test counters in production code: `[ThreadStatic]` increments on every `SqlWriter.Write` (`SqlWriter.cs:87`, `:97`, `:354`), `_discardVisits` (`:376`), `DataSqlMapper._recordChecks` (`DataSqlMapper.cs:218`) | a thread-static access per write |
| F12 | Minor | A capturing lambda on every `GetTableNameForType` hit (`DataSqlBuilder.Bindings.cs:102-107`); `ThrowIfNotAFilter` twice per update (`DataRepository.cs:769`, `DataSqlBuilder.cs:309`); a new `SlotVisitor` per `ExtractConstantValue` (`DataQueryArgs.cs:653-674`); a `bool[]` per `WriteMatchByKey` (`DataSqlBuilder.cs:795`) | small allocations per call |

Already well optimized (not proposed again): source-generated row readers with ordinal plans, `UnsafeAccessor` for
constructors and setters; telemetry and interceptors free without listeners; DbType mapping in frozen dictionaries; the
thread-static `StringBuilder` of `SqlWriter`; constants read without `Expression.Compile`; cached column bindings, insert
columns and table names; compiled SQL built once per builder; one lazily opened connection per scope; batches split by
the parameter and row limits; `TOP 1` and `SingleRow` for first-row reads.

## Resolution plan

Every change is in System.Data and in the generator that writes its row readers (System.Generators). Each step is
measured with the benchmark that showed the finding and kept only if it gains. Breaking changes are free.

1. **F1: typed reads.** `DataRecordValue.Read<T>` reads a value type with the typed getter (`GetGuid`, `GetInt32`,
   `GetDecimal`, `GetDateTime`, and the other scalars, chosen by `typeof(T)`, without a box) when the reader's field type
   is `T`; any other case keeps `GetValue` and `DataScalarConverter`, so conversions and data values stay as they are.
   If checking the field type per value costs too much, the reader plan records once per reader which columns match and
   the generator passes that flag. Tests: every scalar type read back on each dialect of the integration suite; a column
   whose database type differs from the property (int into long, decimal into double) still converts; no allocation per
   row for a row of value types.
2. **F2, F3: one plan per reader.** The repository asks the mapper once per reader for a row mapper (a new
   `IDataSqlMapper` member with a default implementation that calls `MapToResult`, so a custom mapper keeps working) and
   calls it for each row: no weak-table lookup, no shape check, no scalar check, no plan lookup per row. `ReaderPlans`
   creates its dictionaries when first needed. `MapToResult` keeps working for a caller that maps rows itself. Tests: a
   reader reused for two shapes (Npgsql) still maps each one; a custom mapper is still called; zero allocation per row.
3. **F4: one iterator per query.** `QueryAsync` reads the rows in one async iterator; notifications pass their state
   without capturing closures; the observation is allocated only when an interceptor or a listener needs it. Tests: the
   existing interceptor, telemetry, cancellation and reader-disposal tests; an early `break` closes the reader.
4. **F5: translation without global state.** Whether a node contains a parameter is computed once per translation and
   kept for that translation only (no static weak table, no closure per node); a node is evaluated as a constant once;
   the dialect caches quoted identifiers; the column list is written once; bindings are built without the extra
   collections. Tests: the golden SQL corpus unchanged; a deep tree stays linear (the test that reads the visit count
   asserts it through the result instead, see step 9).
5. **F6: binding a compiled query.** Static lambdas on the plan caches; the parameters of the template are copied once,
   with only the argument slots replaced; a compiled update keeps its SQL and binds its values. Tests: the compiled-query
   tests, the same SQL for two bindings, arguments not shared between two calls.
6. **F7: batch insert.** The writer's parameter list is sized to rows × columns; a value is written as a parameter
   without a closure; parameter names come from a cache per prefix and index; each row's text is written straight to the
   writer; the column list is kept with the insert columns. Tests: the golden SQL corpus; 100 and 1,000 rows split by
   the limits; no array on the large object heap for 100 rows of 8 columns.
7. **F8: parameter binding.** `SqlParameterBinder.Apply` indexes the list and reads each parameter by reference; values
   that need no unwrapping skip the data-value lookups. Tests: the binder tests on every dialect.
8. **F9, F10, F12: identity, scopes, minors.** SQL Server's identity insert skips the unused fragment, searches the
   identity once and reads the single value with `ExecuteScalar` when the statement returns one column; the connection
   scope creates its semaphore only when opening concurrently; the unit of work keeps its repositories in a plain
   dictionary under its lock and disposes them without a snapshot; the other minors removed. Tests: identity read back
   on each dialect; concurrent first use of a scope; a unit of work disposing its repositories once.
9. **F11: test counters out of the hot path.** The counters leave production code; the tests that used them assert the
   same properties through allocation (`GC.GetAllocatedBytesForCurrentThread`) or the result.
10. Final benchmark (three launches), results appended here; README updated where the behavior changes (the row mapper
    member of `IDataSqlMapper`).

Expected after the plan: 1,000 rows from +44% to about +10% and 113 KB less; a command 3 KB less; a select by key from
an expression from 5.0 to about 3 µs to build, compiled from 1.8 to under 1 µs; a batch of 100 rows from 166 µs and
386 KB to about 50 µs and 150 KB to build.

## Results (2026-10-05, final code, three launches per benchmark)

Reports: `.superpowers/sdd/data-benchmarks/final-*.md`. "Before" is the measurement above (one launch); ratios are to the
statement written by hand in the same run.

### Reads

| | Before | After |
|---|---|---|
| By key | 1.13x, 16.6 KB | 1.11x, 13.7 KB |
| By key, compiled | 1.09x, 11.2 KB | 1.05x, 9.8 KB |
| Page of 20, projected | 1.06x, 21.8 KB | 1.11x, 18.5 KB |
| Page of 20, compiled | 0.99x, 12.3 KB | 1.03x, 10.6 KB |
| Count | 1.05x, 10.5 KB | 1.06x, 9.4 KB |
| All 1,000 rows | **1.44x, 368 KB** | **1.24x, 257 KB** (by hand 253 KB) |

The anatomy's run of the same 1,000 rows gives 1.10x through the repository (1,045 µs against 954 µs) and 1.11x for
the mapper on a raw reader: the rows cost what typed reads cost, and the repository's pipeline adds no time.

### Writes

| | Before | After |
|---|---|---|
| Insert one | 1.03x, 12.8 KB | 1.04x, 9.6 KB |
| Insert returning the identity | 1.02x, 10.5 KB | 1.04x, 9.0 KB |
| Update by key (updater) | 1.10x, 12.6 KB | 1.09x, 11.0 KB |
| Update the entity | 1.08x, 12.5 KB | 1.05x, 9.7 KB |
| Delete by key | 1.08x, 9.3 KB | 1.06x, 8.4 KB |
| Transaction: insert, update, commit | 1.06x, 22.8 KB | 1.05x, 18.7 KB |
| Insert 100 rows | 1.04x, **613 KB** | 0.93x, **343 KB** (by hand 319 KB) |

### Anatomy

| Step | Before | After |
|---|---|---|
| `BuildSelect` by key, from an expression | 5.0 µs, 5.6 KB | 2.1 µs, 4.1 KB |
| `BuildSelect` by key, compiled and bound | 1.8 µs, 3.8 KB | 1.5 µs, 2.8 KB |
| `BuildUpdate` by key | 6.2 µs, 6.4 KB | 2.9 µs, 5.1 KB |
| `BuildInsert`, one entity | 1.8 µs, 4.8 KB | 0.39 µs, 1.8 KB |
| `BuildInsertBatch`, 100 entities | 166 µs, 386 KB | 24 µs, 109 KB |
| 8 parameters bound (by hand 0.30 µs, 1.9 KB) | 0.79 µs | 0.50 µs, 1.8 KB |
| A compiled command by key repeated in one scope | 9.9 KB per command | 1.04x, 8.5 KB (by hand 6.3 KB) |
| 1,000 rows of a `SqlDataReader` through the repository | 377 KB | 1.10x, 262 KB (by hand 260 KB) |

Within the run-to-run variation of a round trip (2 to 3%), every operation but the expression-built page and update
costs what the statement written by hand costs; those two keep the translation of their expression (about 2 and 3 µs)
and their command allocations. The repository allocates 2 to 4 KB more per operation than the hand-written code: its
scope, the command observation, the bound statement.

### What changed in behaviour

- `IDataSqlMapper.CreateRowMapper` (default implementations), `IBoundDataQuery.BuildExists`; `ExistsAsync` of a
  compiled query sends `EXISTS`, and `Prepare` builds it.
- `QueryAsync` and `QueryRawAsync` check their arguments when called; the SQL is built and the command sent at each
  enumeration.
- A raw `DBNull` parameter is typed `Object`, a data value parameter its primitive's type.
