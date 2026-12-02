# Security Model

## Parameterized Query Safety

The Xpandables.Data ADO.NET repository layer follows a **parameterized query-first** design to prevent SQL injection attacks.

### Core Principle: SQL Injection Prevention

Every value the library writes into SQL is a parameter. SQL that you write yourself (raw queries, raw sources) **must** pass its values as `SqlParameter` objects or interpolated values the library turns into parameters:

- ✅ **Safe**: `DataQuery` predicates, inserts, updates and deletes (values are always parameters)
- ✅ **Safe**: raw SQL with a `SqlParameter` for every variable value
- ❌ **Unsafe**: string concatenation or string interpolation of values into SQL text

### Parameterized Query Pattern

`SqlParameter` (namespace `System.Data`) is a `readonly record struct` with a required `Name` (without the dialect's
prefix) and a `Value`, plus optional `Type`, `Direction`, `Size`, `Precision` and `Scale`, and the members of an array or
table-valued parameter (`Kind`, `TypeName`, `ElementType`, `Values`).

**Correct Usage:**

```csharp
SqlParameter[] parameters =
[
	new SqlParameter { Name = "productId", Value = productId },
	new SqlParameter { Name = "minPrice", Value = minPrice }
];

await foreach (Product product in repository.QueryRawAsync<Product>(
	"SELECT * FROM Products WHERE Id = @productId AND Price > @minPrice",
	parameters,
	cancellationToken))
{
	// ...
}
```

**Incorrect Usage (DO NOT USE):**

```csharp
// ❌ DANGEROUS: String interpolation allows SQL injection
var sql = $"SELECT * FROM Products WHERE Id = {productId} AND Price > {minPrice}";
var products = repository.QueryRawAsync<Product>(sql, cancellationToken: cancellationToken);

// ❌ DANGEROUS: String concatenation allows SQL injection
sql = "SELECT * FROM Products WHERE Id = " + productId + " AND Price > " + minPrice;
```

### Raw SQL Queries via QueryRawAsync and ExecuteAsync

`IDataRepository<TData>` accepts raw SQL for specific use cases. Every `QueryRawAsync` overload takes its values as
`IEnumerable<SqlParameter>?` and streams its rows as an `IAsyncEnumerable<TResult>`; `ExecuteAsync` takes them the same
way and returns the number of affected rows:

```csharp
// repository is an IDataRepository<Product>

// 1. Rows mapped to TResult (a scalar or a data record)
IAsyncEnumerable<Product> rows = repository.QueryRawAsync<Product>(
	"SELECT * FROM Products WHERE Id = @id",
	[new SqlParameter { Name = "id", Value = id }],
	cancellationToken);

// 2. With a custom mapper function, called with the reader on each row
IAsyncEnumerable<ProductName> mapped = repository.QueryRawAsync(
	"SELECT Id, Name FROM Products WHERE Id = @id",
	(DbDataReader reader) => new ProductName(reader.GetInt32(0), reader.GetString(1)),
	[new SqlParameter { Name = "id", Value = id }],
	cancellationToken);

// 3. With a selector applied to the entity read from the row (the SQL selects every column of the entity)
IAsyncEnumerable<ProductName> selected = repository.QueryRawAsync(
	"SELECT * FROM Products WHERE Id = @id",
	(Product product) => new ProductName(product.Id, product.Name),
	[new SqlParameter { Name = "id", Value = id }],
	cancellationToken);

// Commands
int affected = await repository.ExecuteAsync(
	"UPDATE Products SET Archived = 1 WHERE Id = @id",
	[new SqlParameter { Name = "id", Value = id }],
	cancellationToken);
```

**⚠️ Important**: When using raw SQL, you MUST:

1. **Use SqlParameter objects for all dynamic values** - never use string interpolation
2. **Validate the SQL query string** - ensure it comes from trusted sources only
3. **Avoid building SQL in loops** - pre-build the query and parameter collection

On Oracle, raw SQL binds by position: list the parameters in placeholder order, each placeholder once, or set
`OracleConfiguration.BindByName = true` at start-up.

### SQL Injection Examples

#### ✅ Safe - Using InsertAsync with entity mapping

```csharp
var product = new Product { Name = "Widget", Price = 19.99m };
int id = await repository.InsertAsync<int>(product, cancellationToken);
// The SQL builder creates a parameterized INSERT statement
```

#### ✅ Safe - Using QueryAsync with a DataQuery

```csharp
DataQuery<Product, Product> query = DataQuery
	.For<Product>()
	.Where(p => p.Price > minPrice && p.Name.Contains(searchTerm))
	.OrderBy(p => p.Name)
	.Build();

IAsyncEnumerable<Product> products = repository.QueryAsync(query, cancellationToken);
// Every value in the expression becomes a parameter
```

#### ✅ Safe - Using QueryRawAsync with SqlParameters

```csharp
var parameter = new SqlParameter { Name = "searchTerm", Value = "%" + userInput + "%" };
var sql = "SELECT * FROM Products WHERE Name LIKE @searchTerm";
IAsyncEnumerable<Product> products = repository.QueryRawAsync<Product>(sql, [parameter], cancellationToken);
// The LIKE pattern is built BEFORE parameterization, then parameter-safe
```

#### ❌ UNSAFE - String interpolation in raw SQL

```csharp
// DO NOT DO THIS
var userInput = GetUserInput();
var sql = $"SELECT * FROM Products WHERE Name LIKE '%{userInput}%'";
// userInput could contain: %' OR '1'='1' --> SQL injection!
```

#### ❌ UNSAFE - Building SQL in loops

```csharp
// DO NOT DO THIS
var sql = "SELECT * FROM Products WHERE Id IN (";
for (int i = 0; i < ids.Length; i++)
{
	sql += ids[i];
	if (i < ids.Length - 1) sql += ",";
}
sql += ")";
// This is vulnerable and inefficient
```

### Secure Patterns for Common Scenarios

#### Pattern 1: Multiple Values in IN Clause

```csharp
// ✅ SAFEST: let the query builder expand the set into parameters
DataQuery<Product, Product> query = DataQuery
	.For<Product>()
	.Where(p => ids.Contains(p.Id))     // IN (@p0, @p1, ...)
	.Build();

// ✅ SAFE: raw SQL with one parameter per value
SqlParameter[] parameters = ids
	.Select((id, index) => new SqlParameter { Name = $"id{index}", Value = id })
	.ToArray();

var placeholders = string.Join(",", ids.Select((_, i) => $"@id{i}"));
var sql = $"SELECT * FROM Products WHERE Id IN ({placeholders})";

IAsyncEnumerable<Product> products = repository.QueryRawAsync<Product>(sql, parameters, cancellationToken);
```

The placeholders are generated by your code, never taken from input, so interpolating them is safe. In a `DataQuery`,
a large set is split into batches at the dialect's limit, or bound as a single parameter: an array on PostgreSQL, a
table-valued parameter on SQL Server when a table type is registered (see the
[System.Data README](./System.Data/README.md)). Raw SQL is yours to batch.

#### Pattern 2: Dynamic WHERE Clauses

```csharp
// ✅ SAFEST: express optional filters in the predicate; closure-only branches are removed before SQL is written
DataQuery<Product, Product> query = DataQuery
	.For<Product>()
	.Where(p => (nameFilter == null || p.Name.Contains(nameFilter))
		&& (minPrice == null || p.Price >= minPrice.Value))
	.Build();

// ✅ SAFE: raw SQL with a parameter list built from the conditions
var parameters = new List<SqlParameter>();
var conditions = new List<string>();

if (!string.IsNullOrEmpty(nameFilter))
{
	conditions.Add("Name LIKE @name");
	parameters.Add(new SqlParameter { Name = "name", Value = $"%{nameFilter}%" });
}

if (minPrice.HasValue)
{
	conditions.Add("Price >= @minPrice");
	parameters.Add(new SqlParameter { Name = "minPrice", Value = minPrice.Value });
}

var where = conditions.Count > 0 ? "WHERE " + string.Join(" AND ", conditions) : "";
var sql = $"SELECT * FROM Products {where}";

IAsyncEnumerable<Product> products = repository.QueryRawAsync<Product>(
	sql,
	parameters,
	cancellationToken);
```

#### Pattern 3: Database Schema Names

```csharp
// ✅ SAFE: schema names come from configuration or [Table(Schema = ...)], not user input
var schemaName = "dbo"; // From configuration
var sql = $"SELECT * FROM [{schemaName}].Products WHERE Id = @id";

IAsyncEnumerable<Product> products = repository.QueryRawAsync<Product>(
	sql,
	[new SqlParameter { Name = "id", Value = id }],
	cancellationToken);
```

### Query Sources

`DataQuery.For<TData>(DataQuerySource source)` reads from something other than the entity's table. The source states what it is, and only two of its forms carry text of yours:

```csharp
// ✅ SAFE: a name is quoted by the dialect — [reporting].[vw_ActiveProducts]
DataQuery.For<Product>(DataQuerySource.Table("vw_ActiveProducts", schema: "reporting"))

// ✅ SAFE: interpolated values become parameters — dbo.GetOrders(@p0, @p1)
DataQuery.For<Product>(DataQuerySource.Raw($"dbo.GetOrders({customerId}, {since})"))
DataQuery.For<Product>(DataQuerySource.Subquery($"SELECT * FROM Products WHERE Region = {region}"))

// ✅ SAFE: another query, translated by the same builder with its own parameters
DataQuery.For<Product>(DataQuerySource.Subquery(activeProducts))

// ❌ UNSAFE: text built before interpolation is SQL, not a value
string fn = $"dbo.GetOrders({customerId})";          // concatenated by you
DataQuery.For<Product>(DataQuerySource.Raw($"{fn}"))  // the whole call becomes @p0 — a broken query, not an injection
DataQuery.For<Product>(DataQuerySource.Raw(FormattableStringFactory.Create(fn)))  // this one IS an injection
```

Only the literal text of the interpolated string reaches the statement. A `Raw` or `Subquery` whose *format* comes from user input is the same vulnerability as any dynamic SQL; a `Table` name from configuration is safe because it is quoted, never interpreted.

### Telemetry

The `Xpandables.Data` spans record the SQL text (`db.query.text`) only when
`ConfigureTelemetry(options => options.RecordCommandText = true)` is set on the `AddXData` builder, and never record
parameter values.

### Security Checklist

Before submitting code that uses `QueryRawAsync`, `ExecuteAsync` or builds dynamic SQL:

- [ ] All variable values are passed as `SqlParameter` objects
- [ ] No string interpolation (`$"..."`) of values used in constructing SQL
- [ ] No string concatenation (`+`) of values used in constructing SQL
- [ ] SQL injection test cases added to test suite
- [ ] Code review confirms parameterization
- [ ] Source names/schemas come from configuration, not user input

### Third-Party Libraries

If using third-party query builders (Dapper, etc.):

- Ensure they support parameterized queries
- Never override their parameterization
- Use their built-in parameter mapping features
- Avoid dropping down to raw SQL unless necessary

### Known Limitations

#### 1. Column Names Cannot Be Parameterized

Column names, table names, and schema names cannot be parameterized in SQL:

```csharp
// ❌ Does NOT work - can't parameterize column names
var sql = "SELECT @columnName FROM Products";

// ✅ Use whitelisted column names with validation
var allowedColumns = new[] { "Id", "Name", "Price", "CreatedDate" };
if (!allowedColumns.Contains(columnName))
	throw new InvalidOperationException($"Invalid column: {columnName}");

sql = $"SELECT [{columnName}] FROM Products";
```

`DataQuery` takes its table and column names from the record metadata and quotes them; only raw SQL needs this check.

#### 2. Operators Cannot Be Parameterized

Comparison operators must be part of the SQL:

```csharp
// ❌ Does NOT work - can't parameterize operator
var sql = "SELECT * FROM Products WHERE Price @operator @value";

// ✅ Use conditional SQL building
var (op, value) = GetOperatorAndValue(...);
var validOperators = new[] { ">", ">=", "<", "<=", "=", "!=" };

if (!validOperators.Contains(op))
	throw new InvalidOperationException($"Invalid operator: {op}");

sql = $"SELECT * FROM Products WHERE Price {op} @value";
SqlParameter[] parameters = [new SqlParameter { Name = "value", Value = value }];
```

### Reporting Security Issues

If you discover a potential SQL injection vulnerability or other security issue:

1. **Do not** create a public GitHub issue
2. Report it privately through GitHub:
   [Report a vulnerability](https://github.com/Francescolis/Xpandables.Net/security/advisories/new) (the repository's
   **Security** tab → **Report a vulnerability**). Only the maintainers see the report, and the discussion and the fix
   stay private until an advisory is published.
3. Include:
   - Description of the vulnerability
   - Reproduction steps
   - Potential impact
   - Suggested fix (if applicable)

## Additional Security Measures

### Result Failures

A `Result` is built explicitly, and an exception becomes a result only through `ToResult()`, which never copies the
exception message into the title by itself:

```csharp
Result<Product> CreateProduct(ProductInput input)
{
	try
	{
		ValidateInput(input);
		var product = new Product { /* ... */ };
		return Result.Success(product);
	}
	catch (ValidationException ex)
	{
		// 400 with the validation errors; no exception message in the title
		return ex.ToResult().ToResult<Product>();
	}
}
```

Pass `reason: ex.Message` only when the audience may see the message (Xpandables.AspNetCore.Net does so in
development only). The exception itself is never serialized (`[JsonIgnore]`).

### REST Response Validation

`ToRestResponseValidated` checks the value type before converting a response:

```csharp
// ✅ SAFE: throws InvalidOperationException when the value is not a Product
RestResponse response = await restClient.SendAsync(request, cancellationToken);
RestResponse<Product> typedResponse = response.ToRestResponseValidated<Product>(throwOnMismatch: true);
```

### REST Client Resilience

Xpandables.Rests retries only when `AddXRestClientWithResilience` is used with `RestClientOptions.Retry` set, and
then only the idempotent methods by default (`RestRetryOptions.RetryableMethods`: GET, HEAD, OPTIONS, TRACE, PUT,
DELETE): a POST or PATCH retried after a timeout could be applied twice. Request and response bodies are logged
only when `Logging.LogRequestBody` / `Logging.LogResponseBody` are set, truncated to `Logging.MaxLoggedBodyLength`;
the request URI is logged without its query string unless `Logging.LogQueryString` is set.

## See Also

- [OWASP SQL Injection Prevention Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/SQL_Injection_Prevention_Cheat_Sheet.html)
- [Microsoft - SQL Injection](https://learn.microsoft.com/en-us/sql/relational-databases/security/sql-injection)
- [CWE-89: SQL Injection](https://cwe.mitre.org/data/definitions/89.html)
