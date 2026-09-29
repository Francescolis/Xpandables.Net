# 📦 System.AsyncPaged

[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET Version](https://img.shields.io/badge/.NET-10.0-purple.svg)](https://dotnet.microsoft.com/download)
[![NuGet Version](https://img.shields.io/nuget/v/Xpandables.AsyncPaged.svg)](https://www.nuget.org/packages/Xpandables.AsyncPaged)
[![NuGet Downloads](https://img.shields.io/nuget/dt/Xpandables.AsyncPaged.svg)](https://www.nuget.org/packages/Xpandables.AsyncPaged)

**Asynchronous paginated enumeration with cursor-based and offset-based strategies, LINQ extensions, and JSON serialization**

[Features](#-key-features) • [Getting Started](#-getting-started) • [Pagination](#-pagination) • [LINQ Extensions](#-linq-extensions) • [JSON Serialization](#-json-serialization) • [Cursor Pagination](#-cursor-pagination)

---

## 📋 Overview

**Xpandables.AsyncPaged** provides `IAsyncPagedEnumerable<T>` and `IAsyncPagedEnumerator<T>` — async enumerables with pagination metadata. Includes offset-based (`Pagination`) and cursor-based (`CursorOptions<T>`) strategies, LINQ-style operators (filtering, projection, ordering, joins, grouping, set operations, windowing), JSON streaming to/from `PipeWriter`/`PipeReader`/`Stream`, and `IQueryable<T>` pagination normalization.

---

## 🚀 Getting Started

```bash
dotnet add package Xpandables.AsyncPaged
```

---

## 📄 Pagination

```csharp
using System.Collections.Generic;

// Create a paginated enumerable from any IAsyncEnumerable<T>
IAsyncEnumerable<Order> source = GetOrdersAsync();
IAsyncPagedEnumerable<Order> paged = source.ToAsyncPagedEnumerable(
    Pagination.Create(pageSize: 20, currentPage: 1));

// Iterate with pagination context
var enumerator = paged.GetAsyncEnumerator();
while (await enumerator.MoveNextAsync())
{
    var order = enumerator.Current;
}

// Access pagination state
Pagination pagination = await paged.GetPaginationAsync();
Console.WriteLine($"Page {pagination.CurrentPage} ({pagination.TotalCount} items)");

// Use extension methods
var orders = await source.ToListAsync();
var firstPage = await source.ToArrayAsync();
```

### Pagination Strategies

```csharp
var manual = Pagination.Create(pageSize: 20, currentPage: 1);
var pageAware = source.ToAsyncPagedEnumerable(PaginationStrategy.PageAware);
var itemAware = source.ToAsyncPagedEnumerable(PaginationStrategy.ItemAware);

// Aliases
var perPage = PaginationStrategy.PerPage;   // same as PageAware
var perItem = PaginationStrategy.PerItem;    // same as ItemAware
```

---

## 🔗 LINQ Extensions

The library provides LINQ operators in the `System.Linq` namespace for `IAsyncPagedEnumerable<T>`.

### Aligned with `System.Linq.AsyncEnumerable`

Every deferred operator of `System.Linq.AsyncEnumerable` (.NET 10) has a paged overload with **the same signature**
— names, parameter names, defaults, nullability — with the receiver and the return type made paged, and **the same
behaviour**: argument validation, `ParamName`, exceptions, enumeration order, laziness, `null` keys. 89 of them are
generated from the BCL surface (see System.Generators' README, "Paged operators"); `ThenBy`/`ThenByDescending` are
written by hand. A few older overloads that duplicate one of them (for example `Distinct()` or the comparer-less
`GroupBy`) are kept for binary compatibility, hidden from IntelliSense, and forward to it.

```csharp
using System.Linq;

IAsyncPagedEnumerable<Order> source = GetOrdersAsync();

// Still IAsyncPagedEnumerable<T> at every step — no suffix, no cast.
IAsyncPagedEnumerable<string> report = source
    .Where(o => o.Total > 100)
    .OrderByDescending(o => o.CreatedOn)
    .ThenBy(o => o.Total)
    .Select(o => $"{o.Id}: {o.Total}");

Pagination pagination = await report.GetPaginationAsync();
```

**Why the paged overload is chosen.** The paged classes live in `System.Linq`, like `AsyncEnumerable`, so one
`using System.Linq;` brings both into the same candidate set. A paged overload is the BCL signature with a more
derived receiver, so C# overload resolution prefers it — no cast, no ambiguity. It is not chosen when you call
`AsyncEnumerable.Where(paged, …)` statically, when the receiver's static type is `IAsyncEnumerable<T>`, or when a
closer extension (your own namespace, a `using static`) wins first.

| Category | Operators |
| --- | --- |
| Filtering / projection | `Where`, `Select`, `SelectMany`, `Cast`, `OfType`, `Index` |
| Partitioning | `Take` (count and `Range`), `Skip`, `TakeLast`, `SkipLast`, `TakeWhile`, `SkipWhile`, `Chunk` |
| Ordering | `Order`, `OrderDescending`, `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending` (sync and async keys), `Reverse`, `Shuffle` |
| Set operations | `Distinct`, `DistinctBy`, `Union`, `UnionBy`, `Intersect`, `IntersectBy`, `Except`, `ExceptBy`, `Concat`, `Append`, `Prepend`, `DefaultIfEmpty`, `Zip` |
| Joins | `Join`, `GroupJoin`, `LeftJoin`, `RightJoin` |
| Grouping / aggregation | `GroupBy`, `CountBy`, `AggregateBy` |
| Windowing (no BCL equivalent) | `Window`, `WindowedSum`, `WindowedAverage`, `WindowedMin`, `WindowedMax` (optional `IComparer<T>`), `Pairwise`, `Scan` — each with a cancellation-aware `(item, cancellationToken) => ValueTask<…>` form except `Window` and `Scan(seed, func)` |

```csharp
IAsyncPagedEnumerable<Customer> enriched = source
    .Select(async (Order o, CancellationToken ct) => await LoadCustomerAsync(o.CustomerId, ct));

IOrderedAsyncPagedEnumerable<Order> byCustomer = source
    .OrderBy(async (o, ct) => await LoadRegionAsync(o.CustomerId, ct))
    .ThenBy(o => o.CreatedOn);
```

### Ordering and `ThenBy`

`OrderBy`, `OrderByDescending`, `Order` and `OrderDescending` (sync or async keys) return
`IOrderedAsyncPagedEnumerable<T>`, which is what makes `ThenBy`/`ThenByDescending` available. Ordering is the BCL's:
stable, every key computed once per element — including `ThenBy`'s key, which runs for every element and not only
to break ties. An ordering result uses `PaginationStrategy.Manual`; a strategy set on the ordered sequence (with
`WithStrategy` or a `With*Pagination` method) is kept through `ThenBy`/`ThenByDescending`.

> **Note:** ordering, `Reverse`, `Shuffle` and `RightJoin` buffer the whole sequence before yielding; `Take(Range)`
> counted from the end keeps a bounded look-ahead.

### Pagination through operators

Operators never recompute pagination. The returned sequence exposes the source's pagination unchanged. It describes
the source query, not the items this operator yields:

| Family | Operators | Items yielded vs forwarded `TotalCount` |
| --- | --- | --- |
| Count-preserving (1:1) | `Select`, `Cast`, `Index`, `Reverse`, ordering, `Shuffle`, `Scan(func)`, `GroupJoin` | consistent |
| Filtering | `Where`, `OfType`, `TakeWhile`, `SkipWhile`, `Take`, `Skip`, `TakeLast`, `SkipLast`, `Distinct(By)`, `Except(By)`, `Intersect(By)` | fewer: `TotalCount` overstates |
| Shortened by construction | `Zip` (shorter input), `Pairwise` (n−1), `Window`/`Windowed*` (n−w+1) | fewer |
| Growing | `Concat`, `Union(By)`, `Prepend`, `Append`, `SelectMany`, `Scan(seed, func)` (n+1), `DefaultIfEmpty` | more: `TotalCount` understates |
| Re-shaped | `Chunk`, `GroupBy`, `CountBy`, `AggregateBy`, `Join`, `LeftJoin` | counts source items, not groups or rows |
| Driven by another sequence | `RightJoin` | unrelated |

With two sequences (`Concat`, `Union`, `Zip`, joins) only the receiver's pagination is used. Results use
`PaginationStrategy.Manual`, except `Skip(0)`/`SkipLast(0)` (which return the source itself) and `ThenBy`, which keeps
the strategy of the ordered sequence it refines.
When the count of what an operator yields matters, materialize: `await sequence.MaterializeAsync()` reports
`Pagination.FromTotalCount(itemCount)`.

### Disposal

`IAsyncPagedEnumerable<T>` is `IAsyncDisposable`. Every operator result disposes its paged receiver when it is
disposed (once, however many times you call it), so disposing the end of a chain releases the root — an HTTP
response, a `PipeReader`, a database reader. The other sequences of an operator (`second`, `inner`, …) are not
disposed, as in the BCL. Consequently, two results built from one source share it:

```csharp
var cheap = orders.Where(o => o.Total < 10);
var dear = orders.Where(o => o.Total > 1000);
await cheap.DisposeAsync();   // disposes `orders`: `dear` can no longer be enumerated
```

Dispose the source (or the last result) once you are done with every branch.

Terminal operators return a scalar, so there is no pagination to preserve and the BCL versions are
used directly:

```csharp
List<Order> list = await source.ToListAsync();
Order[] array = await source.ToArrayAsync();
var dict = await source.ToDictionaryAsync(o => o.Id);
var lookup = await source.ToLookupAsync(o => o.CustomerId);
```

---

## 🔄 JSON Serialization

```csharp
using System.Text.Json;

// Serialize to PipeWriter
await JsonSerializer.SerializeAsyncPaged(pipeWriter, pagedEnumerable, jsonTypeInfo);

// Deserialize from a Stream or a PipeReader: returns the enumerable at once, reading as it is enumerated
IAsyncPagedEnumerable<T?> result = JsonSerializer.DeserializeAsyncPagedEnumerable(pipeReader, jsonTypeInfo);

// From HttpContent: the body is read once and shared by every WithStrategy view (pagination from one view, the
// items from another); the items can be enumerated once across them
IAsyncPagedEnumerable<T?> items = httpContent.ReadFromJsonAsAsyncPagedEnumerable(jsonTypeInfo);
```

---

## 🚀 AOT Compatibility

Xpandables.AsyncPaged has no reflection path: every JSON API takes a `JsonTypeInfo<T>` or a `JsonSerializerContext`,
and the paged LINQ operators are generated by Xpandables.Generators when the library itself builds (nothing is
generated in, or required from, your project). An `IQueryable<T>` source runs through the caller's own query provider:
an in-memory `AsQueryable()` inherits that provider's trimming and Native AOT behavior, not the library's.

---

## 🎯 Cursor Pagination

```csharp
using System.Collections.Generic;

// Define cursor options
var cursor = CursorOptions
    .For<Order>()
    .WithKey(order => order.Id)
    .Take(20)
    .Forward()
    .Build();

// Use with paginated enumerable
IAsyncPagedEnumerable<Order> paged = source.ToAsyncPagedEnumerable(cursor);

// Navigate pages
while (await enumerator.MoveNextAsync())
{
    // each page uses cursor-based keyset navigation
}
```

### Cursor Builder

```csharp
// Fluent builder
var options = CursorOptions<Order>
    .WithKey(o => o.Id)           // cursor field
    .Take(20)                     // page size
    .Forward()                    // CursorDirection.Forward
    .Build();                     // → CursorOptions<Order>
```

---

## 🏗️ IQueryable Integration

`AsyncPagedEnumerable.Create(query, …)` removes `Skip`/`Take` from the query to count the total, and reads the page
from them. Pass an asynchronous count delegate so the count does not block a thread on a database provider; it
receives the query without `Skip`/`Take`:

```csharp
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;

IQueryable<Order> query = dbContext.Orders
    .Where(o => o.Status == "Active")
    .OrderBy(o => o.Id)
    .Skip(40)
    .Take(20);

IAsyncPagedEnumerable<Order> page = AsyncPagedEnumerable.Create(
    query,
    (countQuery, ct) => new ValueTask<long>(countQuery.LongCountAsync(ct)));

Pagination pagination = await page.GetPaginationAsync(); // PageSize 20, CurrentPage 3, TotalCount = all active orders
```

`AsyncPagedEnumerable.Create(query)` without the delegate counts with `LongCount()`, which blocks the calling thread
on a database provider.

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `System.Collections.Generic` | `IAsyncPagedEnumerable<T>`, `IOrderedAsyncPagedEnumerable<T>`, `IAsyncPagedEnumerator<T>`, `AsyncPagedEnumerable<T>`, `AsyncPagedEnumerator<T>`, `Pagination`, `CursorOptions<T>`, `CursorOptionsBuilder`, `QueryPaginationNormalizer` |
| `System.Linq` | `MaterializationExtensions`, `JoinExtensions`, `OuterJoinExtensions`, `GroupingExtensions`, `ProjectionExtensions`, `PaginationExtensions`, `OrderingExtensions`, `TransformationExtensions`, `SetExtensions`, `SetByExtensions`, `AggregationExtensions`, `WindowingExtensions` |
| `System.Text.Json` | `JsonSerializerExtensions`, `JsonDeserializerExtensions` |
| `System.Net.Http.Json` | `HttpContentExtensions` |

---

## 📄 License

Apache License 2.0 — see the [LICENSE](../LICENSE) file for details.

---

<div align="center">

**Built with ❤️ using .NET 10**

[⬆ back to top](#-xpandablesnet)

</div>
