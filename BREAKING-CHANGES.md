# Breaking changes

## 11.1.0

### Paged LINQ operators dropped the `Paged` suffix

Every operator on `IAsyncPagedEnumerable<T>` in `System.Linq` was renamed to its BCL name:
`SelectPaged` → `Select`, `WherePaged` → `Where`, `OrderByPaged` → `OrderBy`, and so on for the whole
set. The `PagedAsync` suffix is gone too — asynchronous selectors are now overloads of the same name,
exactly as in `System.Linq.AsyncEnumerable`.

**Why.** With a suffix, the natural call — `source.Where(...)` — bound to the BCL operator and returned
`IAsyncEnumerable<T>`, silently dropping the pagination metadata. Nothing warned about it; you had to
remember the suffix at every call. Sharing the BCL names makes the paged overload win on the receiver
conversion, so a chain stays paged by default and the failure mode disappears.

**What to do.** Delete the suffix at every call site:

```csharp
// before
var result = source.WherePaged(x => x.Active).SelectPaged(x => x.Name);

// after — same behaviour, still IAsyncPagedEnumerable<T>
var result = source.Where(x => x.Active).Select(x => x.Name);
```

### `Cast` and `OfType` take one type argument

`CastPaged<TSource, TResult>()` and `OfTypePaged<TSource, TResult>()` became `Cast<TResult>()` and
`OfType<TResult>()`, matching the BCL. The source element type is no longer written out — it binds
through the covariance of `IAsyncPagedEnumerable<T>`.

```csharp
// before
var ints = source.CastPaged<object, int>();

// after
var ints = source.Cast<int>();
```

### Three non-BCL overloads were removed

They collided with the BCL-shaped overloads under lambda type inference, making ordinary calls
ambiguous rather than merely different:

| Removed | Use instead |
| --- | --- |
| `Select(Func<T, ValueTask<TResult>>)` | `Select(Func<T, CancellationToken, ValueTask<TResult>>)` |
| `SelectMany(Func<T, CancellationToken, IAsyncEnumerable<TCollection>>)` | `SelectMany(Func<T, IAsyncEnumerable<TCollection>>)` |
| `SelectMany(Func<T, CancellationToken, IAsyncEnumerable<TCollection>>, Func<T, TCollection, TResult>)` | `SelectMany(Func<T, IAsyncEnumerable<TCollection>>, Func<T, TCollection, TResult>)` |

```csharp
// before
var names = source.SelectPagedAsync(async x => await LoadNameAsync(x));

// after — the token is now an explicit parameter
var names = source.Select(async (Order x, CancellationToken ct) => await LoadNameAsync(x, ct));
```

### `OrderBy` and `OrderByDescending` return `IOrderedAsyncPagedEnumerable<T>`

The return type narrowed from `IAsyncPagedEnumerable<T>` so that `ThenBy`/`ThenByDescending` can
compose. Assignments to `IAsyncPagedEnumerable<T>` keep working; explicit `var` declarations now infer
the ordered interface.

Ordering is also **stable** now. It previously used `List<T>.Sort`, which is unstable, so elements with
equal keys could come back in any order. Equal keys now keep their source order — which is what makes a
subordinate `ThenBy` key refine the ordering rather than replace it.

## 11.0.0

Package validation reports **no public API breaks** between 10.0.10 and 11.0.0: every entry below is a
behavioural change behind an unchanged signature. Source and binary compatibility are preserved.

### A column holding a serialized collection or object no longer maps to a composite property

`DataSqlMapper` used to do two things to make a composite target work:

- split a text column on commas to fill a collection property, and
- deserialize any value that merely *started* with `{` or `[` into the target type, inside a `catch { }`.

Both silently corrupted ordinary text. A `Description` column reading `Red, green` became a two-element
collection; a comment beginning `{` was fed to a deserializer and, when that failed, swallowed.

Such a conversion now throws `InvalidCastException` with a message naming the source and target types and
pointing at the fix.

**What to do.** Map the column to a `string` property and deserialize it yourself:

```csharp
// before — relied on the implicit split/deserialize
public IReadOnlyList<string> Tags { get; set; }

// after — explicit, and it cannot misread a text column
public string TagsJson { get; set; }
public IReadOnlyList<string> Tags => JsonSerializer.Deserialize<List<string>>(TagsJson) ?? [];
```

### Pipeline behaviors of equal order now run in registration order

`RequestPipelineCache`, `StreamPipelineCache` and `StreamPagedPipelineCache` sorted behaviors with
`Array.Sort(T[], Comparison<T>)`, which is an unstable introsort. Behaviors sharing an order — including
every behavior with no configured order at all, which all compared equal at `int.MaxValue` — were left in
an arbitrary sequence that depended on how many were registered.

Ordering is now stable: behaviors sharing an order keep the order they were registered in.

**What to do.** Nothing, unless a pipeline depended on the previous arbitrary sequence. If two behaviors
must run in a particular relative order, give them explicit `Order` values in `HandlerOptions` rather than
relying on either the old behaviour or the new one.

### A null builder throws `ArgumentNullException` instead of `NullReferenceException`

The fluent `RestRequestBuilder` extension methods now validate their `builder` and `parameters` arguments.
Code that passed null and caught `NullReferenceException` must catch `ArgumentNullException` instead.

### `System.AsyncPaged` no longer exposes internals to `Xpandables.Data`

`InternalExtensions` — a 758-line near-copy of `ObjectExtensions` from `System.Net` — was dead inside
`System.AsyncPaged` after the cursor rework, surviving only to serve `System.Data` through
`InternalsVisibleTo("Xpandables.Data")`. Both the file and the `InternalsVisibleTo` are gone;
`Xpandables.AsyncPaged` has no internal consumers and takes no new dependency.

This is only observable to a fork that relied on that back-channel.

### Behavioural notes that are not breaking changes

- `DataSqlMapper` now resolves constructors, ordinals and property setters once per reader instead of once
  per row, and invalidates that plan when the reader's column shape changes (`NextResult`, or a provider
  such as Npgsql reusing one reader object across commands). Results are unchanged.
- The pipeline caches skip building the behavior chain entirely when no behaviors are registered, and skip
  the `HandlerOptions` lookup when nothing can be reordered.
