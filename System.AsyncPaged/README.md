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

Each enumeration reads the source, as with any `IAsyncEnumerable<T>`. The pagination is computed once and
shared. For a source created without pagination (`ToAsyncPagedEnumerable()` / `AsyncPagedEnumerable.Create(source)`),
the pagination is the number of items, and computing it never reads the source a second time: it reuses the
count of a completed enumeration, joins an enumeration in progress (reading its remaining items ahead), or
reads the source once and replays the items to the enumerations that follow — so a single-shot source (a
channel, a network stream) works. `WithStrategy(...)` returns a view over the same source, pagination and
lifetime; disposing any view disposes the source.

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

They **use the same names as `System.Linq.AsyncEnumerable`** and win overload resolution because
`IAsyncPagedEnumerable<T>` is the more derived receiver. A chain therefore stays paged without any
special syntax — the return type remains `IAsyncPagedEnumerable<T>` and the pagination metadata flows
through every step:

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

Deferred operators covering the full `AsyncEnumerable` surface:

| Category | Operators |
| --- | --- |
| Filtering / projection | `Where`, `Select`, `SelectMany`, `Cast`, `OfType`, `Index` |
| Partitioning | `Take` (count and `Range`), `Skip`, `TakeLast`, `SkipLast`, `TakeWhile`, `SkipWhile`, `Chunk` |
| Ordering | `Order`, `OrderDescending`, `OrderBy`, `OrderByDescending`, `ThenBy`, `ThenByDescending`, `Reverse`, `Shuffle` |
| Set operations | `Distinct`, `DistinctBy`, `Union`, `UnionBy`, `Intersect`, `IntersectBy`, `Except`, `ExceptBy`, `Concat`, `Append`, `Prepend`, `DefaultIfEmpty`, `Zip` |
| Joins | `Join`, `GroupJoin`, `LeftJoin`, `RightJoin` |
| Grouping / aggregation | `GroupBy`, `CountBy`, `AggregateBy` |
| Windowing (no BCL equivalent) | `Window`, `WindowedSum`, `WindowedAverage`, `WindowedMin`, `WindowedMax`, `Pairwise`, `Scan` |

Each operator provides the same overloads as its BCL counterpart, including the cancellation-aware
asynchronous selector forms:

```csharp
IAsyncPagedEnumerable<Customer> enriched = source
    .Select(async (Order o, CancellationToken ct) => await LoadCustomerAsync(o.CustomerId, ct));
```

### Ordering and `ThenBy`

`OrderBy` and `OrderByDescending` return `IOrderedAsyncPagedEnumerable<T>`, which is what makes
`ThenBy`/`ThenByDescending` available. All keys are applied in a **single stable sort**, so a
subordinate key refines the ordering before it rather than replacing it:

```csharp
IOrderedAsyncPagedEnumerable<Person> ordered = people
    .OrderBy(p => p.LastName)
    .ThenBy(p => p.FirstName)
    .ThenByDescending(p => p.Age);
```

> **Note:** ordering, `Reverse`, `Shuffle`, `RightJoin` and a `Take(Range)` counted from the end
> buffer the whole sequence before yielding.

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

// Deserialize from PipeReader or Stream: { "pagination": {...}, "items": [...] }
IAsyncPagedEnumerable<T?> result = JsonSerializer.DeserializeAsyncPagedEnumerable(pipeReader, jsonTypeInfo);

// A top-level array: [ ... ]
IAsyncPagedEnumerable<T?> array = JsonSerializer.DeserializeAsyncPagedEnumerable(stream, topLevelValues: true, jsonTypeInfo);

// From HttpContent
IAsyncPagedEnumerable<T?> items = httpContent.ReadFromJsonAsAsyncPagedEnumerable(jsonTypeInfo);
```

The items and the pagination are read by one parser from one position, whichever is asked first, so asking
for the pagination before (or while) enumerating never loses items. Only the `pagination` and `items`
properties of the root object are recognised. A body without `pagination`, or a top-level array, reports
`Pagination.Empty`. When `pagination` comes after `items` — the serializer writes it first — asking for it
first buffers the items it has to read past. The items of a deserialized sequence can be enumerated once.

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

```csharp
using System.Collections.Generic;

// Normalize query pagination with total count
IQueryable<Order> query = dbContext.Orders.Where(o => o.Status == "Active");
var (pagination, items) = await query.ToAsyncPagedEnumerableAsync(
    pagination: Pagination.Create(pageSize: 20, currentPage: 1));
// Automatically computes total count
```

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
