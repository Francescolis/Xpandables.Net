
using System.Collections.Generic;
using System.Linq;

namespace System.AsyncPaged.Tests;
public sealed class QueryPaginationNormalizerTests
{
    [Fact]
    public void Normalize_WithoutSkipTake_ReturnsNulls()
    {
		IQueryable<int> query = new[] { 1, 2, 3 }.AsQueryable();
        (IQueryable<int> normalized, int? skip, int? take) = QueryPaginationNormalizer.Normalize(query);

        Assert.NotNull(normalized);
        Assert.Null(skip);
        Assert.Null(take);
    }

    [Fact]
    public void Normalize_WithSkipOnly_ExtractsSkip()
    {
		IQueryable<int> query = new[] { 1, 2, 3, 4, 5 }.AsQueryable().Skip(2);
        (_, int? skip, int? take) = QueryPaginationNormalizer.Normalize(query);

        Assert.Equal(2, skip);
        Assert.Null(take);
    }

    [Fact]
    public void Normalize_WithTakeOnly_ExtractsTake()
    {
		IQueryable<int> query = new[] { 1, 2, 3 }.AsQueryable().Take(2);
        (_, int? skip, int? take) = QueryPaginationNormalizer.Normalize(query);

        Assert.Null(skip);
        Assert.Equal(2, take);
    }

    [Fact]
    public void Normalize_WithSkipAndTake_ExtractsBoth()
    {
		IQueryable<int> query = new[] { 1, 2, 3, 4, 5, 6, 7 }.AsQueryable().Skip(3).Take(4);
        (IQueryable<int> normalized, int? skip, int? take) = QueryPaginationNormalizer.Normalize(query);

        Assert.Equal(3, skip);
        Assert.Equal(4, take);
    }

    [Fact]
    public void Normalize_RemovesSkipTakeFromQuery()
    {
		IQueryable<int> source = new[] { 1, 2, 3, 4, 5 }.AsQueryable();
		IQueryable<int> paginated = source.Skip(2).Take(2);
        (IQueryable<int> normalized, _, _) = QueryPaginationNormalizer.Normalize(paginated);

        Assert.Equal(5, normalized.Count());
    }

    [Fact]
    public void Normalize_NullQuery_ThrowsArgumentNull()
    {
        IQueryable<int> query = null!;
        Assert.Throws<ArgumentNullException>(() => QueryPaginationNormalizer.Normalize(query));
    }

    [Fact]
    public void ExtractSkipTake_WithoutSkipTake_ReturnsNulls()
    {
		IQueryable<int> query = new[] { 1, 2, 3 }.AsQueryable();
        (int? skip, int? take) = QueryPaginationNormalizer.ExtractSkipTake(query);

        Assert.Null(skip);
        Assert.Null(take);
    }

    [Fact]
    public void ExtractSkipTake_WithSkipAndTake_ExtractsValues()
    {
		IQueryable<int> query = new[] { 1, 2, 3, 4, 5 }.AsQueryable().Skip(1).Take(3);
        (int? skip, int? take) = QueryPaginationNormalizer.ExtractSkipTake(query);

        Assert.Equal(1, skip);
        Assert.Equal(3, take);
    }

    [Fact]
    public void ExtractSkipTake_NullQuery_ThrowsArgumentNull()
    {
        IQueryable<int> query = null!;
        Assert.Throws<ArgumentNullException>(() => QueryPaginationNormalizer.ExtractSkipTake(query));
    }

    [Fact]
    public void RemoveSkipTake_RemovesPagination()
    {
		IQueryable<int> source = new[] { 10, 20, 30, 40, 50 }.AsQueryable();
		IQueryable<int> paginated = source.Skip(2).Take(2);

        IQueryable<int> without = QueryPaginationNormalizer.RemoveSkipTake(paginated);

        Assert.Equal(5, without.Count());
        Assert.Equal([10, 20, 30, 40, 50], without.ToList());
    }

    [Fact]
    public void RemoveSkipTake_WithoutSkipTake_ReturnsSameCount()
    {
		IQueryable<int> source = new[] { 1, 2, 3 }.AsQueryable();

        IQueryable<int> result = QueryPaginationNormalizer.RemoveSkipTake(source);

        Assert.Equal(3, result.Count());
    }

    [Fact]
    public void RemoveSkipTake_NullQuery_ThrowsArgumentNull()
    {
        IQueryable<int> query = null!;
        Assert.Throws<ArgumentNullException>(() => QueryPaginationNormalizer.RemoveSkipTake(query));
    }

    [Fact]
    public void Normalize_WithChainedSkipTake_ExtractsLastValues()
    {
		IQueryable<int> query = new[] { 1, 2, 3, 4, 5, 6 }.AsQueryable()
            .Skip(1).Take(2).Skip(1).Take(3);

        (_, int? skip, int? take) = QueryPaginationNormalizer.Normalize(query);

        Assert.Equal(1, skip);
        Assert.Equal(2, take);
    }

    [Fact]
    public void Normalize_WithComplexExpression_PreservesOrder()
    {
		IQueryable<int> query = new[] { 3, 1, 4, 1, 5, 9 }.AsQueryable()
            .Where(x => x > 2)
            .OrderBy(x => x)
            .Skip(1)
            .Take(3);
        (IQueryable<int> normalized, int? skip, int? take) = QueryPaginationNormalizer.Normalize(query);

        Assert.Equal(1, skip);
        Assert.Equal(3, take);
        Assert.Equal(4, normalized.Count());
    }

    [Fact]
    public void Normalize_UsesGenericTypeCorrectly()
    {
		IQueryable<string> query = new[] { "a", "b", "c" }.AsQueryable().Skip(1).Take(1);
        (IQueryable<string> normalized, int? skip, int? take) = QueryPaginationNormalizer.Normalize(query);

        Assert.Equal(1, skip);
        Assert.Equal(1, take);
        Assert.Equal(3, normalized.Count());
    }
}
