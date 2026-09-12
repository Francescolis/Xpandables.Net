# Security Model

## Parameterized Query Safety

The Xpandables.Net ADO.NET repository layer enforces a **parameterized query-first** design to prevent SQL injection attacks.

### Core Principle: SQL Injection Prevention

All dynamic SQL queries **must** use parameterized queries (`SqlParameter`) to prevent SQL injection. This is enforced throughout the codebase:

- ✅ **Safe**: Queries using `SqlParameter` objects for all variable values
- ❌ **Unsafe**: String concatenation or string interpolation in SQL queries

### Parameterized Query Pattern

**Correct Usage:**

```csharp
// Using QueryAsync with parameterized queries
var parameters = new[]
{
	new SqlParameter("@productId", productId),
	new SqlParameter("@minPrice", minPrice)
};

var products = await repository.QueryAsync(
	sql: "SELECT * FROM Products WHERE Id = @productId AND Price > @minPrice",
	parameters,
	cancellationToken);
```

**Incorrect Usage (DO NOT USE):**

```csharp
// ❌ DANGEROUS: String interpolation allows SQL injection
var sql = $"SELECT * FROM Products WHERE Id = {productId} AND Price > {minPrice}";
var products = await repository.QueryAsync(sql, parameters, cancellationToken);

// ❌ DANGEROUS: String concatenation allows SQL injection
var sql = "SELECT * FROM Products WHERE Id = " + productId + " AND Price > " + minPrice;
```

### Raw SQL Queries via QueryRawAsync

The `DataRepository.QueryRawAsync<TResult>` methods accept raw SQL for specific use cases:

```csharp
// Three overloads available:

// 1. With default mapping from SQL query
var results = await repository.QueryRawAsync<TResult>(
	sql: "SELECT ... FROM ...",
	parameters: new[] { new SqlParameter("@id", id) },
	cancellationToken);

// 2. With custom mapper function
var results = await repository.QueryRawAsync<TResult>(
	sql: "SELECT ... FROM ...",
	mapper: reader => new TResult { ... },
	parameters: new[] { new SqlParameter("@id", id) },
	cancellationToken);

// 3. With LINQ expression selector
var results = await repository.QueryRawAsync<TResult>(
	sql: "SELECT ... FROM ...",
	selector: entity => new TResult { ... },
	parameters: new[] { new SqlParameter("@id", id) },
	cancellationToken);
```

**⚠️ Important**: When using QueryRawAsync, you MUST:

1. **Use SqlParameter objects for all dynamic values** - never use string interpolation
2. **Validate the SQL query string** - ensure it comes from trusted sources only
3. **Avoid building SQL in loops** - pre-build the query and parameter collection

### SQL Injection Examples

#### ✅ Safe - Using InsertAsync with entity mapping

```csharp
var product = new Product { Name = "Widget", Price = 19.99 };
var id = await repository.InsertAsync<int>(product, cancellationToken);
// The SQL builder automatically creates parameterized INSERT statement
```

#### ✅ Safe - Using QueryAsync with parameters

```csharp
var query = DataQuery
	.For<Product>()
	.Where(p => p.Price > minPrice)
	.OrderBy(p => p.Name);

var products = await repository.QueryAsync(query, cancellationToken);
// Expression-based queries use parameterized queries internally
```

#### ✅ Safe - Using QueryRawAsync with SqlParameters

```csharp
var parameter = new SqlParameter("@searchTerm", "%" + userInput + "%");
var sql = "SELECT * FROM Products WHERE Name LIKE @searchTerm";
var products = await repository.QueryRawAsync<Product>(sql, new[] { parameter }, cancellationToken);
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
// ✅ SAFE: Use parameterized table-valued values or build parameter list
var parameters = ids.Select((id, index) => 
	new SqlParameter($"@id{index}", id)).ToArray();

var placeholders = string.Join(",", ids.Select((_, i) => $"@id{i}"));
var sql = $"SELECT * FROM Products WHERE Id IN ({placeholders})";

var products = await repository.QueryRawAsync<Product>(
	sql,
	mapper: reader => /* ... */,
	parameters,
	cancellationToken);
```

#### Pattern 2: Dynamic WHERE Clauses

```csharp
// ✅ SAFE: Build parameter list based on conditions
var parameters = new List<SqlParameter>();
var conditions = new List<string>();

if (!string.IsNullOrEmpty(nameFilter))
{
	conditions.Add("Name LIKE @name");
	parameters.Add(new SqlParameter("@name", $"%{nameFilter}%"));
}

if (minPrice.HasValue)
{
	conditions.Add("Price >= @minPrice");
	parameters.Add(new SqlParameter("@minPrice", minPrice.Value));
}

var where = conditions.Count > 0 ? "WHERE " + string.Join(" AND ", conditions) : "";
var sql = $"SELECT * FROM Products {where}";

var products = await repository.QueryRawAsync<Product>(
	sql,
	parameters: parameters.ToArray(),
	cancellationToken: cancellationToken);
```

#### Pattern 3: Database Schema Names

```csharp
// ✅ SAFE: Use connection string context or whitelisted schema names
// Schema names come from configuration, not user input

var schemaName = "dbo"; // From configuration
var sql = $"SELECT * FROM [{schemaName}].Products WHERE Id = @id";

var products = await repository.QueryRawAsync<Product>(
	sql,
	parameters: new[] { new SqlParameter("@id", id) },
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

### Security Checklist

Before submitting code that uses `QueryRawAsync` or builds dynamic SQL:

- [ ] All variable values are passed as `SqlParameter` objects
- [ ] No string interpolation (`$"..."`) used in constructing SQL
- [ ] No string concatenation (`+`) used in constructing SQL
- [ ] SQL injection test cases added to test suite
- [ ] Code review confirms parameterization
- [ ] Source names/schemas come from configuration, not user input

### Third-Party Libraries

If using third-party query builders (LINQ-to-SQL, Dapper, etc.):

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

var sql = $"SELECT [{columnName}] FROM Products";
```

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

var sql = $"SELECT * FROM Products WHERE Price {op} @value";
var parameters = new[] { new SqlParameter("@value", value) };
```

### Reporting Security Issues

If you discover a potential SQL injection vulnerability or other security issue:

1. **Do not** create a public GitHub issue
2. Contact the maintainers privately via email
3. Include:
   - Description of the vulnerability
   - Reproduction steps
   - Potential impact
   - Suggested fix (if applicable)

## Additional Security Measures

### Result Validation

The `Result<T>` pattern provides validated error handling and eliminates unsafe exception-to-result implicit conversions:

```csharp
// ✅ SAFE: Explicit failure construction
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
		return Result.Failure<Product>(
			statusCode: HttpStatusCode.BadRequest,
			error: ex.Message);
	}
}
```

### REST Response Validation

The `RestResponse` conversion validates type compatibility:

```csharp
// ✅ SAFE: Throws InvalidOperationException if type mismatch
var response = await GetRestResponse();
var typedResponse = response.ToRestResponseValidated<Product>(throwOnMismatch: true);
```

## See Also

- [OWASP SQL Injection Prevention Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/SQL_Injection_Prevention_Cheat_Sheet.html)
- [Microsoft - Protecting Against SQL Injection](https://learn.microsoft.com/en-us/sql/relational-databases/tables/primary-and-foreign-key-constraints)
- [CWE-89: SQL Injection](https://cwe.mitre.org/data/definitions/89.html)
