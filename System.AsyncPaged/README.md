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
    pagination: new Pagination(pageSize: 20, page: 1));

// Iterate with pagination context
var enumerator = paged.GetAsyncEnumerator();
while (await enumerator.MoveNextAsync())
{
    var order = enumerator.Current;
}

// Access pagination state
var pagination = paged.Pagination;
Console.WriteLine($"Page {pagination.Page} of {pagination.TotalPages} ({pagination.TotalCount} items)");

// Use extension methods
var orders = await source.ToListAsync();
var firstPage = await source.ToArrayAsync();
```

### Pagination Strategies

```csharp
var manual = new Pagination(strategy: PaginationStrategy.Manual);
var pageAware = new Pagination(pageSize: 20, page: 1, strategy: PaginationStrategy.PageAware);
var itemAware = new Pagination(pageSize: 20, page: 1, totalCount: 500, strategy: PaginationStrategy.ItemAware);

// Aliases
var perPage = PaginationStrategy.PerPage;   // same as PageAware
var perItem = PaginationStrategy.PerItem;    // same as ItemAware
```

---

## 🔗 LINQ Extensions

The library provides LINQ-style operators in the `System.Linq` namespace for `IAsyncPagedEnumerable<T>`:

```csharp
using System.Linq;

IAsyncPagedEnumerable<Order> source = GetOrdersAsync();

// Filtering
var filtered = source.Where(o => o.Total > 100);

// Projection
var projections = source.Select(o => new { o.Id, o.Total });

// Ordering
var ordered = source.OrderBy(o => o.CreatedOn)
    .ThenByDescending(o => o.Total);

// Pagination
var paged = source.Page(pageSize: 20, page: 1);

// Set operations
var union = source1.Union(source2);
var intersect = source1.Intersect(source2);
var except = source1.Except(source2);

// Joins
var joined = source.Join(other, o => o.Id, o => o.OrderId, (o, i) => new { o, i });

// Grouping
var grouped = source.GroupBy(o => o.CustomerId);

// Windowing
var windowed = source.Window(50);

// Materialization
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

// Deserialize from PipeReader
IAsyncPagedEnumerable<T> result = await JsonSerializer.DeserializeAsyncPaged<T>(
    pipeReader, jsonTypeInfo);

// From HttpContent (requires Xpandables.AsyncPaged)
var items = await httpContent.ReadFromPagedJsonAsync<T>(jsonTypeInfo);
```

---

## 🎯 Cursor Pagination

```csharp
using System.Collections.Generic;

// Define cursor options
var cursor = CursorOptions<Order>
    .OrderBy(o => o.Id)
    .Take(20)
    .Forward()
    .Build();

// Use with paginated enumerable
IAsyncPagedEnumerable<Order> paged = source.ToAsyncPagedEnumerable(cursor);

// Navigate pages
while (enumerator.MoveNext())
{
    // each page uses cursor-based keyset navigation
}
```

### Cursor Builder

```csharp
// Fluent builder
var options = CursorOptions<Order>
    .OrderBy(o => o.Id)           // cursor field
    .ThenByDescending(o => o.CreatedOn)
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
    pagination: new Pagination(pageSize: 20, page: 1));
// Automatically computes total count
```

---

## 📦 Package Contents

| Namespace | Types |
|-----------|-------|
| `System.Collections.Generic` | `IAsyncPagedEnumerable<T>`, `IAsyncPagedEnumerator<T>`, `AsyncPagedEnumerable<T>`, `AsyncPagedEnumerator<T>`, `Pagination`, `CursorOptions<T>`, `CursorOptionsBuilder`, `QueryPaginationNormalizer` |
| `System.Linq` | `MaterializationExtensions`, `JoinExtensions`, `GroupingExtensions`, `ProjectionExtensions`, `PaginationExtensions`, `OrderingExtensions`, `TransformationExtensions`, `SetExtensions`, `WindowingExtensions` |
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
