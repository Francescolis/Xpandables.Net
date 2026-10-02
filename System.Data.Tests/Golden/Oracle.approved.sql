=== select.identity
SELECT t0."Id",
    t0."Name",
    t0."Note",
    t0."Quantity",
    t0."Price",
    t0."Ratio",
    t0."Active",
    t0."Archived",
    t0."Created",
    t0."Shipped",
    t0."Status",
    t0."Stage",
    t0."Review",
    t0."Phase",
    t0."Flags",
    t0."CustomerId",
    t0."ParentId",
    t0."Rank",
    t0."Version"
FROM "Orders" t0
=== select.anonymous
SELECT t0."Id" AS "Id",
    t0."Name" AS "Name",
    (t0."Price" * t0."Quantity") AS "Total"
FROM "Orders" t0
=== select.memberinit
SELECT t0."Id" AS "Id",
    t0."Price" AS "Amount"
FROM "Orders" t0
=== select.client
SELECT t0."Id",
    t0."Name",
    t0."Note",
    t0."Quantity",
    t0."Price",
    t0."Ratio",
    t0."Active",
    t0."Archived",
    t0."Created",
    t0."Shipped",
    t0."Status",
    t0."Stage",
    t0."Review",
    t0."Phase",
    t0."Flags",
    t0."CustomerId",
    t0."ParentId",
    t0."Rank",
    t0."Version"
FROM "Orders" t0
=== select.distinct
SELECT DISTINCT t0."Status"
FROM "Orders" t0
=== join.inner
SELECT t0."Id",
    t1."Name"
FROM "Orders" t0 INNER JOIN "sales"."Customers" t1 ON (t0."CustomerId" = t1."Id")
=== join.left.alias
SELECT t0."Id",
    cu."City"
FROM "Orders" t0 LEFT JOIN "sales"."Customers" cu ON (t0."CustomerId" = cu."Id")
WHERE (cu."City" IS NOT NULL)
=== join.right
SELECT t0."Id"
FROM "Orders" t0 RIGHT JOIN "sales"."Customers" t1 ON (t0."CustomerId" = t1."Id")
=== join.full
SELECT t0."Id"
FROM "Orders" t0 FULL OUTER JOIN "sales"."Customers" t1 ON (t0."CustomerId" = t1."Id")
=== join.cross
SELECT t0."Id",
    t1."Name"
FROM "Orders" t0 CROSS JOIN "sales"."Customers" t1
=== join.self
SELECT t0."Id",
    parent."Name"
FROM "Orders" t0 INNER JOIN "Orders" parent ON (t0."ParentId" = parent."Id")
=== join.two
SELECT t0."Id"
FROM "Orders" t0 INNER JOIN "sales"."Customers" t1 ON (t0."CustomerId" = t1."Id") INNER JOIN "Lines" t2 ON (t2."OrderId" = t0."Id")
WHERE ((t1."City" = :p0) AND (t2."Amount" > :p1))
  p0 = 'Paris'
  p1 = 10
=== groupby.having
SELECT t0."Status" AS "Status",
    COUNT(*) AS "Count",
    SUM(t0."Price") AS "Total"
FROM "Orders" t0
GROUP BY t0."Status"
HAVING (COUNT(*) > :p0)
  p0 = 1
=== groupby.anonymous
SELECT t0."Status" AS "Status",
    t0."CustomerId" AS "CustomerId",
    MAX(t0."Price") AS "Max",
    MIN(t0."Price") AS "Min",
    AVG(t0."Price") AS "Avg",
    COUNT(DISTINCT t0."Name") AS "Names",
    COUNT(t0."Note") AS "Notes"
FROM "Orders" t0
GROUP BY t0."Status", t0."CustomerId"
=== orderby
SELECT t0."Id"
FROM "Orders" t0
ORDER BY t0."Name" ASC, t0."Created" DESC
=== orderby.joined
SELECT t0."Id"
FROM "Orders" t0 INNER JOIN "sales"."Customers" t1 ON (t0."CustomerId" = t1."Id")
ORDER BY t1."Name" ASC
=== top
SELECT t0."Id"
FROM "Orders" t0 ORDER BY NULL OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY
=== take
SELECT t0."Id"
FROM "Orders" t0 ORDER BY NULL OFFSET 0 ROWS FETCH NEXT 5 ROWS ONLY
=== skip
SELECT t0."Id"
FROM "Orders" t0 ORDER BY NULL OFFSET 20 ROWS
=== skip.take.ordered
SELECT t0."Id"
FROM "Orders" t0
ORDER BY t0."Id" ASC OFFSET 20 ROWS FETCH NEXT 10 ROWS ONLY
=== page
SELECT t0."Id"
FROM "Orders" t0
ORDER BY t0."Id" ASC OFFSET 50 ROWS FETCH NEXT 25 ROWS ONLY
=== page.zero.unordered
SELECT t0."Id"
FROM "Orders" t0 ORDER BY NULL OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY
=== limit
SELECT t0."Id"
FROM "Orders" t0 ORDER BY NULL OFFSET 0 ROWS FETCH NEXT 3 ROWS ONLY
=== exists
SELECT CASE WHEN EXISTS (SELECT t0."Id",
    t0."Name",
    t0."Note",
    t0."Quantity",
    t0."Price",
    t0."Ratio",
    t0."Active",
    t0."Archived",
    t0."Created",
    t0."Shipped",
    t0."Status",
    t0."Stage",
    t0."Review",
    t0."Phase",
    t0."Flags",
    t0."CustomerId",
    t0."ParentId",
    t0."Rank",
    t0."Version"
FROM "Orders" t0
WHERE (t0."Active" = 1)) THEN 1 ELSE 0 END FROM DUAL
=== exists.ordered.paged
SELECT CASE WHEN EXISTS (SELECT t0."Id",
    t0."Name",
    t0."Note",
    t0."Quantity",
    t0."Price",
    t0."Ratio",
    t0."Active",
    t0."Archived",
    t0."Created",
    t0."Shipped",
    t0."Status",
    t0."Stage",
    t0."Review",
    t0."Phase",
    t0."Flags",
    t0."CustomerId",
    t0."ParentId",
    t0."Rank",
    t0."Version"
FROM "Orders" t0
ORDER BY t0."Id" ASC OFFSET 0 ROWS FETCH NEXT 1 ROWS ONLY) THEN 1 ELSE 0 END FROM DUAL
=== count
SELECT COUNT(*)
FROM "Orders" t0
WHERE (t0."Quantity" > :p0)
  p0 = 2
=== count.distinct
SELECT COUNT(*) FROM (SELECT DISTINCT t0."Status" AS c0,
    t0."Name" AS c1
FROM "Orders" t0) CountQuery
=== count.groupby
SELECT COUNT(*) FROM (SELECT 1 AS c0
FROM "Orders" t0
GROUP BY t0."Status") CountQuery
=== source.table
SELECT t0."Id"
FROM "rpt"."vw_orders" t0
WHERE (t0."Active" = 1)
=== source.raw
SELECT t0."Id"
FROM SELECT * FROM Orders WHERE Quantity > :p0 t0
  p0 = 3
=== source.subquery
SELECT t0."Id"
FROM (SELECT t0."Id",
    t0."Name",
    t0."Note",
    t0."Quantity",
    t0."Price",
    t0."Ratio",
    t0."Active",
    t0."Archived",
    t0."Created",
    t0."Shipped",
    t0."Status",
    t0."Stage",
    t0."Review",
    t0."Phase",
    t0."Flags",
    t0."CustomerId",
    t0."ParentId",
    t0."Rank",
    t0."Version"
FROM "Orders" t0
WHERE (t0."Quantity" > :p0)) t0
WHERE (t0."Price" > :p1)
  p0 = 5
  p1 = 1
=== eq.int
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Quantity" = :p0)
  p0 = 3
=== ne.string
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" <> :p0)
  p0 = 'x'
=== lt.decimal
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Price" < :p0)
  p0 = 10
=== ge.datetime
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Created" >= :p0)
  p0 = 2024-01-01T00:00:00.0000000
=== eq.null
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Note" IS NULL)
=== ne.null
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Note" IS NOT NULL)
=== null.left
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Note" IS NULL)
=== hasvalue
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Shipped" IS NOT NULL)
=== not.hasvalue
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."ParentId" IS NULL)
=== bool.column
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Active" = 1)
=== bool.not
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Active" = 0)
=== bool.eq.true
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Active" = 1)
=== bool.ne.false
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Active" = 1)
=== bool.nullable.value
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Archived" = 1)
=== bool.nullable.getvalueordefault
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Archived" = 1)
=== bool.nullable.cast
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Archived" = 1)
=== and.or
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."Active" = 1) AND ((t0."Quantity" > :p0) OR (t0."Name" = :p1)))
  p0 = 1
  p1 = 'a'
=== and.const.true
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Active" = 1)
=== and.const.false
SELECT t0."Id"
FROM "Orders" t0
WHERE (1 = 0)
=== or.const.true
SELECT t0."Id"
FROM "Orders" t0
=== not.composite
SELECT t0."Id"
FROM "Orders" t0
WHERE (NOT ((t0."Active" = 1) AND (t0."Quantity" > :p0)))
  p0 = 1
=== and.nonshort
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."Active" = 1) AND (t0."Quantity" > :p0))
  p0 = 1
=== xor.bool
SELECT t0."Id"
FROM "Orders" t0
WHERE (((t0."Active" = 1) OR (t0."Quantity" > :p0)) AND NOT ((t0."Active" = 1) AND (t0."Quantity" > :p1)))
  p0 = 1
  p1 = 1
=== coalesce
SELECT t0."Id"
FROM "Orders" t0
WHERE (COALESCE(t0."Note", :p0) = :p1)
  p0 = 'none'
  p1 = 'x'
=== conditional
SELECT t0."Id"
FROM "Orders" t0
WHERE ((CASE WHEN (t0."Quantity" > :p0) THEN t0."Price" ELSE :p1 END) > :p2)
  p0 = 5
  p1 = 0
  p2 = 1
=== arith
SELECT t0."Id"
FROM "Orders" t0
WHERE ((((t0."Quantity" * :p0) + :p1) - (t0."Quantity" / :p2)) > :p3)
  p0 = 2
  p1 = 1
  p2 = 3
  p3 = 4
=== modulo
SELECT t0."Id"
FROM "Orders" t0
WHERE (MOD(t0."Quantity", :p0) = :p1)
  p0 = 2
  p1 = 0
=== negate
SELECT t0."Id"
FROM "Orders" t0
WHERE ((-t0."Quantity") < :p0)
  p0 = 0
=== flags.and
SELECT t0."Id"
FROM "Orders" t0
WHERE (BITAND(t0."Flags", :p0) = :p1)
  p0 = 1
  p1 = 1
=== flags.or
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."Flags" + :p0 - BITAND(t0."Flags", :p1)) <> :p2)
  p0 = 2
  p1 = 2
  p2 = 0
=== xor.int
SELECT t0."Id"
FROM "Orders" t0
WHERE (BITXOR(t0."Quantity", :p0) > :p1)
  p0 = 3
  p1 = 0
=== equals.method
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Quantity" = :p0)
  p0 = 3
=== getvalueordefault.arg
SELECT t0."Id"
FROM "Orders" t0
WHERE (COALESCE(t0."ParentId", :p0) = :p1)
  p0 = 7
  p1 = 7
=== nullable.value.arith
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."ParentId" + :p0) > :p1)
  p0 = 1
  p1 = 2
=== captured
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" = :p0)
  p0 = 'cap'
=== semantics.relational.ne
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Note" <> :p0)
  p0 = 'x'
=== semantics.relational.columns
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Note" = t0."Name")
=== semantics.csharp.ne
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."Note" <> :p0) OR t0."Note" IS NULL)
  p0 = 'x'
=== semantics.csharp.eq.columns
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Note" = t0."Name")
=== semantics.csharp.ne.onenullable
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."ParentId" <> t0."CustomerId") OR t0."ParentId" IS NULL)
=== semantics.csharp.ne.bothnullable
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."ParentId" <> t0."Rank") OR (t0."ParentId" IS NULL AND t0."Rank" IS NOT NULL) OR (t0."ParentId" IS NOT NULL AND t0."Rank" IS NULL))
=== semantics.csharp.eq.bothnullable
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."ParentId" = t0."Rank") OR (t0."ParentId" IS NULL AND t0."Rank" IS NULL))
=== enum.eq
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Status" = :p0)
  p0 = 1
=== enum.text.eq
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Stage" = :p0)
  p0 = 'Closed'
=== enum.name
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Status" = :p0)
  p0 = GoldenStatus.Active (GoldenStatus)
=== enum.name.invalid
SELECT t0."Id"
FROM "Orders" t0
WHERE (1 = 0)
=== enum.name.ne
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Status" <> :p0)
  p0 = GoldenStatus.Active (GoldenStatus)
=== enum.name.nullable.eq
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Review" = :p0)
  p0 = GoldenStatus.Active (GoldenStatus)
=== enum.name.nullable.ne
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Review" <> :p0)
  p0 = GoldenStatus.Active (GoldenStatus)
=== enum.name.nullable.empty
SELECT t0."Id"
FROM "Orders" t0
WHERE (1 = 0)
=== enum.name.nullable.notempty
SELECT t0."Id"
FROM "Orders" t0
=== enum.name.nullable.text.ne
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Phase" <> :p0)
  p0 = 'Active'
=== enum.name.nullable.csharp.eq
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Review" = :p0)
  p0 = GoldenStatus.Active (GoldenStatus)
=== enum.name.nullable.csharp.ne
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."Review" <> :p0) OR t0."Review" IS NULL)
  p0 = GoldenStatus.Active (GoldenStatus)
=== enum.name.nullable.csharp.empty
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Review" IS NULL)
=== enum.name.nullable.csharp.notempty
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Review" IS NOT NULL)
=== enum.name.nullable.text.csharp.ne
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."Phase" <> :p0) OR t0."Phase" IS NULL)
  p0 = 'Active'
=== enum.text.tostring
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Stage" LIKE :p0 ESCAPE '\')
  p0 = 'Cl%'
=== enum.numeric.tostring
!! NotSupportedException: enum.ToString() over a numeric column is translated only compared with a constant name (e.Status.ToString() == "Active"); compare the enum value instead.
=== string.contains
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" LIKE :p0 ESCAPE '\')
  p0 = '%a\_b\%%'
=== string.contains.ci
SELECT t0."Id"
FROM "Orders" t0
WHERE (UPPER(t0."Name") LIKE UPPER(:p0) ESCAPE '\')
  p0 = '%ab%'
=== string.contains.ordinal
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" LIKE :p0 ESCAPE '\')
  p0 = '%ab%'
=== string.contains.empty
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" IS NOT NULL)
=== string.contains.empty.ci
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" IS NOT NULL)
=== string.startswith
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" LIKE :p0 ESCAPE '\')
  p0 = 'ab%'
=== string.startswith.ci
SELECT t0."Id"
FROM "Orders" t0
WHERE (UPPER(t0."Name") LIKE UPPER(:p0) ESCAPE '\')
  p0 = 'ab%'
=== string.startswith.empty
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" IS NOT NULL)
=== string.endswith
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" LIKE :p0 ESCAPE '\')
  p0 = '%ab'
=== string.endswith.ci
SELECT t0."Id"
FROM "Orders" t0
WHERE (UPPER(t0."Name") LIKE UPPER(:p0) ESCAPE '\')
  p0 = '%ab'
=== string.endswith.empty
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" IS NOT NULL)
=== string.equals
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" = :p0)
  p0 = 'x'
=== string.equals.static.ci
SELECT t0."Id"
FROM "Orders" t0
WHERE (LOWER(t0."Name") = LOWER(:p0))
  p0 = 'x'
=== string.equals.null
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Note" IS NULL)
=== string.equals.empty
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" IS NULL)
=== string.empty.eq
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" IS NULL)
=== string.empty.ne
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Note" IS NOT NULL)
=== string.empty.captured
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" IS NULL)
=== string.tolower
SELECT t0."Id"
FROM "Orders" t0
WHERE (LOWER(t0."Name") = :p0)
  p0 = 'x'
=== string.toupper
SELECT t0."Id"
FROM "Orders" t0
WHERE (UPPER(t0."Name") = :p0)
  p0 = 'X'
=== string.trim
SELECT t0."Id"
FROM "Orders" t0
WHERE (TRIM(t0."Name") = :p0)
  p0 = 'x'
=== string.trimstart
SELECT t0."Id"
FROM "Orders" t0
WHERE (LTRIM(t0."Name") = :p0)
  p0 = 'x'
=== string.trimend
SELECT t0."Id"
FROM "Orders" t0
WHERE (RTRIM(t0."Name") = :p0)
  p0 = 'x'
=== string.trim.char
SELECT t0."Id"
FROM "Orders" t0
WHERE (LTRIM(RTRIM(t0."Name", :p0), :p1) = :p2)
  p0 = 'x'
  p1 = 'x'
  p2 = 'a'
=== string.trim.chars
SELECT t0."Id"
FROM "Orders" t0
WHERE (LTRIM(RTRIM(t0."Name", :p0), :p1) = :p2)
  p0 = 'xy'
  p1 = 'xy'
  p2 = 'a'
=== string.trimstart.char
SELECT t0."Id"
FROM "Orders" t0
WHERE (LTRIM(t0."Name", :p0) = :p1)
  p0 = '0'
  p1 = '1'
=== string.trimend.char
SELECT t0."Id"
FROM "Orders" t0
WHERE (RTRIM(t0."Name", :p0) = :p1)
  p0 = '.'
  p1 = 'a'
=== string.substring.1
SELECT t0."Id"
FROM "Orders" t0
WHERE (SUBSTR(t0."Name", :p0 + 1) = :p1)
  p0 = 2
  p1 = 'x'
=== string.substring.2
SELECT t0."Id"
FROM "Orders" t0
WHERE (SUBSTR(t0."Name", :p0 + 1, :p1) = :p2)
  p0 = 1
  p1 = 3
  p2 = 'abc'
=== string.replace
SELECT t0."Id"
FROM "Orders" t0
WHERE (REPLACE(t0."Name", :p0, :p1) = :p2)
  p0 = 'a'
  p1 = 'b'
  p2 = 'x'
=== string.indexof
SELECT t0."Id"
FROM "Orders" t0
WHERE ((INSTR(t0."Name", :p0) - 1) > :p1)
  p0 = 'a'
  p1 = 0
=== string.indexof.ci
SELECT t0."Id"
FROM "Orders" t0
WHERE ((INSTR(LOWER(t0."Name"), LOWER(:p0)) - 1) >= :p1)
  p0 = 'a'
  p1 = 0
=== string.indexof.start
!! NotSupportedException: string.IndexOf with a start index or a count is not supported: SQL has no exact equivalent.
=== string.concat.plus
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."Name" || t0."Note") = :p0)
  p0 = 'x'
=== string.concat.three
SELECT t0."Id"
FROM "Orders" t0
WHERE (((t0."Name" || :p0) || t0."Note") = :p1)
  p0 = '-'
  p1 = 'a-b'
=== string.concat.interpolated
!! NotSupportedException: String method 'Format' is not supported.
=== string.concat.decimal
!! NotSupportedException: Concatenating a Decimal is not supported: SQL formats it differently from C#. Format it in C# first or compare the value itself.
=== string.length
SELECT t0."Id"
FROM "Orders" t0
WHERE (COALESCE(LENGTH(t0."Name"), 0) > :p0)
  p0 = 3
=== string.length.zero
SELECT t0."Id"
FROM "Orders" t0
WHERE (COALESCE(LENGTH(t0."Name"), 0) = :p0)
  p0 = 0
=== string.indexof.empty
SELECT t0."Id"
FROM "Orders" t0
WHERE (0 = :p0)
  p0 = 0
=== string.reversed.contains
!! NotSupportedException: '"abc".Contains(o.Name)' tests a constant against a column: the column is the searched text. Write the test on the column (o.Name.Contains(…)) or use SqlFunctions.Like.
=== string.isnullorempty
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Note" IS NULL)
=== string.isnullorwhitespace
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Note" IS NULL OR TRIM(t0."Note") IS NULL)
=== date.year
SELECT t0."Id"
FROM "Orders" t0
WHERE (EXTRACT(YEAR FROM t0."Created") = :p0)
  p0 = 2024
=== date.month
SELECT t0."Id"
FROM "Orders" t0
WHERE (EXTRACT(MONTH FROM t0."Created") = :p0)
  p0 = 5
=== date.day
SELECT t0."Id"
FROM "Orders" t0
WHERE (EXTRACT(DAY FROM t0."Created") = :p0)
  p0 = 6
=== date.hour
SELECT t0."Id"
FROM "Orders" t0
WHERE (EXTRACT(HOUR FROM CAST(t0."Created" AS TIMESTAMP)) = :p0)
  p0 = 7
=== date.minute
SELECT t0."Id"
FROM "Orders" t0
WHERE (EXTRACT(MINUTE FROM CAST(t0."Created" AS TIMESTAMP)) = :p0)
  p0 = 8
=== date.second
SELECT t0."Id"
FROM "Orders" t0
WHERE (FLOOR(EXTRACT(SECOND FROM CAST(t0."Created" AS TIMESTAMP))) = :p0)
  p0 = 9
=== date.millisecond
SELECT t0."Id"
FROM "Orders" t0
WHERE (FLOOR(MOD(EXTRACT(SECOND FROM CAST(t0."Created" AS TIMESTAMP)), 1) * 1000) = :p0)
  p0 = 10
=== date.dayofyear
SELECT t0."Id"
FROM "Orders" t0
WHERE (TO_NUMBER(TO_CHAR(t0."Created", 'DDD')) = :p0)
  p0 = 127
=== date.dayofweek
SELECT t0."Id"
FROM "Orders" t0
WHERE (MOD(TRUNC(t0."Created") - DATE '1970-01-04', 7) = :p0)
  p0 = 1
=== date.date
SELECT t0."Id"
FROM "Orders" t0
WHERE (TRUNC(t0."Created") = :p0)
  p0 = 2024-01-01T00:00:00.0000000
=== date.nullable.year
SELECT t0."Id"
FROM "Orders" t0
WHERE (EXTRACT(YEAR FROM t0."Shipped") = :p0)
  p0 = 2024
=== date.adddays
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."Created" + NUMTODSINTERVAL(:p0, 'DAY')) > :p1)
  p0 = 7
  p1 = 2024-01-01T00:00:00.0000000
=== date.addmonths
SELECT t0."Id"
FROM "Orders" t0
WHERE (ADD_MONTHS(t0."Created", :p0) > :p1)
  p0 = -1
  p1 = 2024-01-01T00:00:00.0000000
=== date.addyears
SELECT t0."Id"
FROM "Orders" t0
WHERE (ADD_MONTHS(t0."Created", (:p0) * 12) > :p1)
  p0 = 1
  p1 = 2024-01-01T00:00:00.0000000
=== date.addhours
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."Created" + NUMTODSINTERVAL(:p0, 'HOUR')) > :p1)
  p0 = 2
  p1 = 2024-01-01T00:00:00.0000000
=== date.addminutes
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."Created" + NUMTODSINTERVAL(:p0, 'MINUTE')) > :p1)
  p0 = 3
  p1 = 2024-01-01T00:00:00.0000000
=== date.addseconds
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."Created" + NUMTODSINTERVAL(:p0, 'SECOND')) > :p1)
  p0 = 4
  p1 = 2024-01-01T00:00:00.0000000
=== date.addmilliseconds
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."Created" + NUMTODSINTERVAL((:p0) / 1000.0, 'SECOND')) > :p1)
  p0 = 5
  p1 = 2024-01-01T00:00:00.0000000
=== math.abs
SELECT t0."Id"
FROM "Orders" t0
WHERE (ABS(t0."Quantity") > :p0)
  p0 = 1
=== math.ceiling
SELECT t0."Id"
FROM "Orders" t0
WHERE (CEIL(t0."Price") > :p0)
  p0 = 1
=== math.floor
SELECT t0."Id"
FROM "Orders" t0
WHERE (FLOOR(t0."Ratio") > :p0)
  p0 = 1
=== math.round
SELECT t0."Id"
FROM "Orders" t0
WHERE (ROUND(t0."Price", 0) > :p0)
  p0 = 1
=== math.round.digits
SELECT t0."Id"
FROM "Orders" t0
WHERE (ROUND(t0."Price", :p0) > :p1)
  p0 = 2
  p1 = 1
=== math.round.even
!! NotSupportedException: Math.Round is translated only with MidpointRounding.AwayFromZero, which is how SQL's ROUND rounds; C# rounds half to even by default. Use Math.Round(x, MidpointRounding.AwayFromZero) or Math.Round(x, digits, MidpointRounding.AwayFromZero).
=== math.sqrt
SELECT t0."Id"
FROM "Orders" t0
WHERE (SQRT(t0."Ratio") > :p0)
  p0 = 1
=== math.pow
SELECT t0."Id"
FROM "Orders" t0
WHERE (POWER(t0."Ratio", :p0) > :p1)
  p0 = 2
  p1 = 1
=== math.exp
SELECT t0."Id"
FROM "Orders" t0
WHERE (EXP(t0."Ratio") > :p0)
  p0 = 1
=== math.log
SELECT t0."Id"
FROM "Orders" t0
WHERE (LN(t0."Ratio") > :p0)
  p0 = 1
=== math.log10
SELECT t0."Id"
FROM "Orders" t0
WHERE (LOG(10, t0."Ratio") > :p0)
  p0 = 1
=== math.sign
SELECT t0."Id"
FROM "Orders" t0
WHERE (SIGN(t0."Quantity") > :p0)
  p0 = 0
=== set.list
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Id" IN (:p0, :p1, :p2))
  p0 = 1
  p1 = 2
  p2 = 3
=== set.array
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Id" IN (:p0, :p1))
  p0 = 4
  p1 = 5
=== set.empty
SELECT t0."Id"
FROM "Orders" t0
WHERE (1 = 0)
=== set.withnull
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."ParentId" IN (:p0)) OR t0."ParentId" IS NULL)
  p0 = 1
=== set.onlynull
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."ParentId" IS NULL)
=== set.emptystring
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."Name" IN (:p0)) OR t0."Name" IS NULL)
  p0 = 'x'
=== set.not
SELECT t0."Id"
FROM "Orders" t0
WHERE (NOT (t0."Id" IN (:p0, :p1, :p2)))
  p0 = 1
  p1 = 2
  p2 = 3
=== set.batched
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."Id" IN (:p0, :p1)) OR (t0."Id" IN (:p2, :p3)) OR (t0."Id" IN (:p4)))
  p0 = 1
  p1 = 2
  p2 = 3
  p3 = 4
  p4 = 5
=== set.collectionparameter
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Id" IN (:p0, :p1, :p2, :p3, :p4))
  p0 = 1
  p1 = 2
  p2 = 3
  p3 = 4
  p4 = 5
=== set.enum
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Status" IN (:p0, :p1))
  p0 = GoldenStatus.Active (GoldenStatus)
  p1 = GoldenStatus.Closed (GoldenStatus)
=== set.enum.text
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Stage" IN (:p0, :p1))
  p0 = 'Active'
  p1 = 'Closed'
=== set.and.empty
SELECT t0."Id"
FROM "Orders" t0
WHERE (1 = 0)
=== sql.in
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Id" IN (:p0, :p1, :p2))
  p0 = 1
  p1 = 2
  p2 = 3
=== sql.intable
!! NotSupportedException: Table-valued and array parameters are not supported for dialect 'Oracle'. Use a plain Contains or SqlFunctions.In, which is batched into IN lists of 1000 values, or stage the values in a temporary table.
=== sql.inarray
!! NotSupportedException: Table-valued and array parameters are not supported for dialect 'Oracle'. Use a plain Contains or SqlFunctions.In, which is batched into IN lists of 1000 values, or stage the values in a temporary table.
=== sql.like
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" LIKE :p0)
  p0 = 'a%'
=== sql.like.escape
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" LIKE :p0 ESCAPE '!')
  p0 = 'a!%%'
=== sql.like.escape.quote
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" LIKE :p0 ESCAPE '''')
  p0 = 'a'%'
=== sql.notlike
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" NOT LIKE :p0)
  p0 = '%z'
=== sql.between
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Price" BETWEEN :p0 AND :p1)
  p0 = 1
  p1 = 5
=== sql.exists
SELECT t0."Id"
FROM "Orders" t0
WHERE EXISTS (SELECT 1 FROM Lines l WHERE l.OrderId = 1)
=== compiled.where.take
SELECT t0."Id",
    t0."Name",
    t0."Note",
    t0."Quantity",
    t0."Price",
    t0."Ratio",
    t0."Active",
    t0."Archived",
    t0."Created",
    t0."Shipped",
    t0."Status",
    t0."Stage",
    t0."Review",
    t0."Phase",
    t0."Flags",
    t0."CustomerId",
    t0."ParentId",
    t0."Rank",
    t0."Version"
FROM "Orders" t0
WHERE (t0."Quantity" > :p0)
ORDER BY t0."Id" ASC OFFSET 0 ROWS FETCH NEXT :p1 ROWS ONLY
  p0 = 5 (Int32)
  p1 = 10 (Int32)
=== compiled.page
SELECT t0."Id"
FROM "Orders" t0
ORDER BY t0."Id" ASC OFFSET :p0 ROWS FETCH NEXT :p1 ROWS ONLY
  p0 = 40 (Int32)
  p1 = 20 (Int32)
=== compiled.skip.take
SELECT t0."Id"
FROM "Orders" t0
ORDER BY t0."Id" ASC OFFSET :p0 ROWS FETCH NEXT :p1 ROWS ONLY
  p0 = 40 (Int32)
  p1 = 20 (Int32)
=== compiled.top
SELECT t0."Id"
FROM "Orders" t0 ORDER BY NULL OFFSET 0 ROWS FETCH NEXT :p0 ROWS ONLY
  p0 = 3 (Int32)
=== compiled.nullable.string
SELECT t0."Id"
FROM "Orders" t0
WHERE ((t0."Note" = :p0) OR (t0."Note" IS NULL AND :p1 IS NULL))
  p0 = NULL (String)
  p1 = NULL (String)
=== compiled.contains
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Name" LIKE :p0 ESCAPE '\')
  p0 = '%x\_%' (String)
=== compiled.enum.text
SELECT t0."Id"
FROM "Orders" t0
WHERE (t0."Stage" = :p0)
  p0 = 'Closed' (String)
=== compiled.bool
SELECT t0."Id"
FROM "Orders" t0
WHERE (:p0 = 1)
  p0 = True (Boolean)
=== insert
INSERT INTO "Orders" ("Name", "Note", "Quantity", "Price", "Ratio", "Active", "Archived", "Created", "Shipped", "Status", "Stage", "Review", "Phase", "Flags", "CustomerId", "ParentId", "Rank", "Version") VALUES (:p0, :p1, :p2, :p3, :p4, :p5, :p6, :p7, :p8, :p9, :p10, :p11, :p12, :p13, :p14, :p15, :p16, :p17) RETURNING "Id" INTO :p18
  p0 = 'bolt'
  p1 = NULL
  p2 = 3
  p3 = 12.5
  p4 = 0.25
  p5 = True
  p6 = False
  p7 = 2024-05-06T07:08:09.0000000
  p8 = NULL
  p9 = GoldenStatus.Active (GoldenStatus)
  p10 = 'Closed'
  p11 = NULL
  p12 = 'Draft'
  p13 = GoldenFlags.A, C (GoldenFlags)
  p14 = 2
  p15 = NULL
  p16 = NULL
  p17 = 4
  p18 = NULL (Int32) [Output]
=== insert.identity
INSERT INTO "Orders" ("Name", "Note", "Quantity", "Price", "Ratio", "Active", "Archived", "Created", "Shipped", "Status", "Stage", "Review", "Phase", "Flags", "CustomerId", "ParentId", "Rank", "Version") VALUES (:p0, :p1, :p2, :p3, :p4, :p5, :p6, :p7, :p8, :p9, :p10, :p11, :p12, :p13, :p14, :p15, :p16, :p17) RETURNING "Id" INTO :p18
  p0 = 'bolt'
  p1 = NULL
  p2 = 3
  p3 = 12.5
  p4 = 0.25
  p5 = True
  p6 = False
  p7 = 2024-05-06T07:08:09.0000000
  p8 = NULL
  p9 = GoldenStatus.Active (GoldenStatus)
  p10 = 'Closed'
  p11 = NULL
  p12 = 'Draft'
  p13 = GoldenFlags.A, C (GoldenFlags)
  p14 = 2
  p15 = NULL
  p16 = NULL
  p17 = 4
  p18 = NULL (Int32) [Output]
=== insert.batch
INSERT INTO "Orders" ("Name", "Note", "Quantity", "Price", "Ratio", "Active", "Archived", "Created", "Shipped", "Status", "Stage", "Review", "Phase", "Flags", "CustomerId", "ParentId", "Rank", "Version") SELECT :p0, :p1, :p2, :p3, :p4, :p5, :p6, :p7, :p8, :p9, :p10, :p11, :p12, :p13, :p14, :p15, :p16, :p17 FROM DUAL UNION ALL SELECT :p18, :p19, :p20, :p21, :p22, :p23, :p24, :p25, :p26, :p27, :p28, :p29, :p30, :p31, :p32, :p33, :p34, :p35 FROM DUAL
  p0 = 'bolt'
  p1 = NULL
  p2 = 3
  p3 = 12.5
  p4 = 0.25
  p5 = True
  p6 = False
  p7 = 2024-05-06T07:08:09.0000000
  p8 = NULL
  p9 = GoldenStatus.Active (GoldenStatus)
  p10 = 'Closed'
  p11 = NULL
  p12 = 'Draft'
  p13 = GoldenFlags.A, C (GoldenFlags)
  p14 = 2
  p15 = NULL
  p16 = NULL
  p17 = 4
  p18 = 'nut'
  p19 = 'n'
  p20 = 1
  p21 = 1
  p22 = 1
  p23 = False
  p24 = NULL
  p25 = 2024-05-07T00:00:00.0000000
  p26 = NULL
  p27 = GoldenStatus.Draft (GoldenStatus)
  p28 = 'Draft'
  p29 = NULL
  p30 = NULL
  p31 = GoldenFlags.None (GoldenFlags)
  p32 = 3
  p33 = NULL
  p34 = NULL
  p35 = 1
=== update
UPDATE "Orders" SET "Name" = :p0,
    "Quantity" = ("Quantity" + :p1)
WHERE ("Id" = :p2)
  p0 = 'x'
  p1 = 1
  p2 = 1
=== update.source
!! InvalidOperationException: UPDATE operations are not supported when a custom source is specified. Use the default table name instead.
=== delete
DELETE FROM "Orders"
WHERE ("Quantity" = :p0)
  p0 = 0
=== delete.all
DELETE FROM "Orders"
=== delete.take
!! NotSupportedException: DELETE by query takes a filter only, but the query has Take. Select the keys of the rows to change with that query, then DELETE the rows whose key is in that list.
=== delete.join
!! NotSupportedException: DELETE by query takes a filter only, but the query has a join. Select the keys of the rows to change with that query, then DELETE the rows whose key is in that list.
=== delete.distinct
!! NotSupportedException: DELETE by query takes a filter only, but the query has Distinct. Select the keys of the rows to change with that query, then DELETE the rows whose key is in that list.
=== update.top
!! NotSupportedException: UPDATE by query takes a filter only, but the query has Top. Select the keys of the rows to change with that query, then UPDATE the rows whose key is in that list.
=== update.bykey
UPDATE "Orders" SET "Name" = :p0, "Note" = :p1, "Quantity" = :p2, "Price" = :p3, "Ratio" = :p4, "Active" = :p5, "Archived" = :p6, "Created" = :p7, "Shipped" = :p8, "Status" = :p9, "Stage" = :p10, "Review" = :p11, "Phase" = :p12, "Flags" = :p13, "CustomerId" = :p14, "ParentId" = :p15, "Rank" = :p16, "Version" = "Version" + 1 WHERE "Id" = :p17 AND "Version" = :p18
  p0 = 'bolt'
  p1 = NULL
  p2 = 3
  p3 = 12.5
  p4 = 0.25
  p5 = True
  p6 = False
  p7 = 2024-05-06T07:08:09.0000000
  p8 = NULL
  p9 = GoldenStatus.Active (GoldenStatus)
  p10 = 'Closed'
  p11 = NULL
  p12 = 'Draft'
  p13 = GoldenFlags.A, C (GoldenFlags)
  p14 = 2
  p15 = NULL
  p16 = NULL
  p17 = 7
  p18 = 4
=== delete.bykey
DELETE FROM "Orders" WHERE "Id" = :p0 AND "Version" = :p1
  p0 = 7
  p1 = 4
=== value.eq
SELECT t0."Name"
FROM "ValueOrders" t0
WHERE (t0."Id" = :p0)
  p0 = 9
=== value.contains
SELECT t0."Name"
FROM "ValueOrders" t0
WHERE (t0."Id" IN (:p0, :p1))
  p0 = 1
  p1 = 2
=== value.member
SELECT t0."Name"
FROM "ValueOrders" t0
WHERE (t0."Id" > :p0)
  p0 = 3
=== value.nullable.null
SELECT t0."Name"
FROM "ValueOrders" t0
WHERE (t0."Parent" IS NULL)
=== value.insert
INSERT INTO "ValueOrders" ("Id", "Parent", "Name") VALUES (:p0, :p1, :p2)
  p0 = 9
  p1 = 1
  p2 = 'v'
=== value.update.bykey
UPDATE "ValueOrders" SET "Parent" = :p0, "Name" = :p1 WHERE "Id" = :p2
  p0 = 1
  p1 = 'v'
  p2 = 9
