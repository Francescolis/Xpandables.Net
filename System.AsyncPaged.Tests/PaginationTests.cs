
using System.Collections.Generic;

namespace System.AsyncPaged.Tests;
public sealed class PaginationTests
{
    [Fact]
    public void Empty_HasDefaultValues()
    {
        Pagination p = Pagination.Empty;

        Assert.Equal(0, p.PageSize);
        Assert.Equal(0, p.CurrentPage);
        Assert.Null(p.ContinuationToken);
        Assert.Null(p.TotalCount);
    }

    [Fact]
    public void Create_SetsAllProperties()
    {
        Pagination p = Pagination.Create(20, 3, "next-token", 100);

        Assert.Equal(20, p.PageSize);
        Assert.Equal(3, p.CurrentPage);
        Assert.Equal("next-token", p.ContinuationToken);
        Assert.Equal(100, p.TotalCount);
    }

    [Fact]
    public void Create_WithDefaultTokenAndCount_SetsNulls()
    {
        Pagination p = Pagination.Create(10, 1);

        Assert.Null(p.ContinuationToken);
        Assert.Null(p.TotalCount);
    }

    [Fact]
    public void Create_NegativePageSize_ThrowsArgumentOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Pagination.Create(-1, 1));
    }

    [Fact]
    public void Create_NegativeCurrentPage_ThrowsArgumentOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Pagination.Create(10, -1));
    }

    [Fact]
    public void Create_NegativeTotalCount_ThrowsArgumentOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Pagination.Create(10, 1, totalCount: -5));
    }

    [Fact]
    public void FromTotalCount_CreatesWithDefaultValues()
    {
        Pagination p = Pagination.FromTotalCount(50);

        Assert.Equal(50, p.TotalCount);
        Assert.Equal(0, p.PageSize);
        Assert.Equal(0, p.CurrentPage);
        Assert.Null(p.ContinuationToken);
    }

    [Fact]
    public void FromTotalCount_Negative_ThrowsArgumentOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Pagination.FromTotalCount(-1));
    }

    [Fact]
    public void Skip_ReturnsCorrectValue()
    {
        Assert.Equal(0, Pagination.Create(10, 1).Skip);
        Assert.Equal(10, Pagination.Create(10, 2).Skip);
        Assert.Equal(20, Pagination.Create(10, 3).Skip);
        Assert.Equal(0, Pagination.Create(0, 0).Skip);
        Assert.Equal(0, Pagination.Create(10, 0).Skip);
    }

    [Fact]
    public void Take_ReturnsPageSize()
    {
        Assert.Equal(20, Pagination.Create(20, 1).Take);
        Assert.Equal(0, Pagination.Create(0, 0).Take);
    }

    [Fact]
    public void HasContinuation_ReturnsTrue_WhenContinuationTokenIsNotEmpty()
    {
        Assert.True(Pagination.Create(10, 1, "token").HasContinuation);
        Assert.False(Pagination.Create(10, 1).HasContinuation);
        Assert.False(Pagination.Create(10, 1, "").HasContinuation);
        Assert.True(Pagination.Create(10, 1, "  ").HasContinuation);
    }

    [Fact]
    public void IsFirstPage_ReturnsTrue_WhenCurrentPageIsOneOrZero()
    {
        Assert.True(Pagination.Create(10, 1).IsFirstPage);
        Assert.True(Pagination.Create(10, 0).IsFirstPage);
        Assert.False(Pagination.Create(10, 2).IsFirstPage);
    }

    [Fact]
    public void HasPreviousPage_ReturnsTrue_WhenCurrentPageIsGreaterThanOne()
    {
        Assert.False(Pagination.Create(10, 1).HasPreviousPage);
        Assert.True(Pagination.Create(10, 2).HasPreviousPage);
        Assert.False(Pagination.Create(10, 0).HasPreviousPage);
    }

    [Fact]
    public void IsLastPage_ReturnsCorrectly()
    {
        Assert.True(Pagination.Create(10, 3, totalCount: 30).IsLastPage);
        Assert.False(Pagination.Create(10, 2, totalCount: 30).IsLastPage);
        Assert.False(Pagination.Create(10, 1, totalCount: null).IsLastPage);
        Assert.False(Pagination.Create(0, 0, totalCount: 30).IsLastPage);
    }

    [Fact]
    public void HasNextPage_ReturnsCorrectly()
    {
        Assert.False(Pagination.Create(10, 3, totalCount: 30).HasNextPage);
        Assert.True(Pagination.Create(10, 2, totalCount: 30).HasNextPage);
        Assert.False(Pagination.Create(10, 1, totalCount: null).HasNextPage);
        Assert.False(Pagination.Empty.HasNextPage);
    }

    [Fact]
    public void IsUnknown_ReturnsTrue_WhenTotalCountIsNull()
    {
        Assert.True(Pagination.Create(10, 1).IsUnknown);
        Assert.False(Pagination.Create(10, 1, totalCount: 100).IsUnknown);
    }

    [Fact]
    public void IsPaginated_ReturnsCorrectly()
    {
        Assert.False(Pagination.Empty.IsPaginated);
        Assert.True(Pagination.Create(10, 2).IsPaginated);
        Assert.False(Pagination.Create(0, 0).IsPaginated);
    }

    [Fact]
    public void TotalPages_ReturnsCorrectCount()
    {
        Assert.Equal(3, Pagination.Create(10, 1, totalCount: 25).TotalPages);
        Assert.Equal(0, Pagination.Create(10, 1, totalCount: 0).TotalPages);
        Assert.Null(Pagination.Create(10, 1).TotalPages);
        Assert.Null(Pagination.Create(0, 1, totalCount: 10).TotalPages);
    }

    [Fact]
    public void NextPage_IncrementsCurrentPage()
    {
        Pagination p = Pagination.Create(10, 1, "token", 100);
        Pagination next = p.NextPage();

        Assert.Equal(2, next.CurrentPage);
        Assert.Null(next.ContinuationToken);
    }

    [Fact]
    public void NextPage_WithNewContinuationToken_SetsToken()
    {
        Pagination p = Pagination.Create(10, 1, totalCount: 100);
        Pagination next = p.NextPage("new-cursor");

        Assert.Equal(2, next.CurrentPage);
        Assert.Equal("new-cursor", next.ContinuationToken);
    }

    [Fact]
    public void PreviousPage_DecrementsCurrentPage()
    {
        Pagination p = Pagination.Create(10, 3, "token", 100);
        Pagination prev = p.PreviousPage();

        Assert.Equal(2, prev.CurrentPage);
        Assert.Null(prev.ContinuationToken);
    }

    [Fact]
    public void PreviousPage_OnFirstPage_ReturnsSame()
    {
        Pagination p = Pagination.Create(10, 1, "token", 100);
        Pagination prev = p.PreviousPage();

        Assert.Equal(p, prev);
    }

    [Fact]
    public void WithTotalCount_UpdatesTotalCount()
    {
        Pagination p = Pagination.Create(10, 1, totalCount: 50);
        Pagination updated = p.WithTotalCount(100);

        Assert.Equal(100, updated.TotalCount);
        Assert.Equal(10, updated.PageSize);
    }

    [Fact]
    public void WithTotalCount_Negative_ThrowsArgumentOutOfRange()
    {
        Pagination p = Pagination.Create(10, 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => p.WithTotalCount(-1));
    }

    [Fact]
    public void With_NegativeTotalCount_InInit_ThrowsArgumentOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Pagination.Empty with { TotalCount = -1 });
    }

    [Fact]
    public void With_NegativePageSize_InInit_ThrowsArgumentOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Pagination.Empty with { PageSize = -1 });
    }

    [Fact]
    public void With_NegativeCurrentPage_InInit_ThrowsArgumentOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Pagination.Empty with { CurrentPage = -1 });
    }

    [Fact]
    public void Pagination_IsReadonlyRecordStruct()
    {
        Pagination p1 = Pagination.Create(5, 2, "abc", 20);
        Pagination p2 = Pagination.Create(5, 2, "abc", 20);

        Assert.Equal(p1, p2);
        Assert.Equal(p1.GetHashCode(), p2.GetHashCode());
    }

    [Fact]
    public void Pagination_ToString_ContainsValues()
    {
        Pagination p = Pagination.Create(10, 3, "tok", 50);
        string str = p.ToString();

        Assert.Contains("10", str);
        Assert.Contains("3", str);
        Assert.Contains("50", str);
    }

    [Fact]
    public void FromSkipTake_ComputesPageAndSize()
    {
        Pagination paged = Pagination.FromSkipTake(20, 10, 95);
        Pagination unpaged = Pagination.FromSkipTake(null, null, 7);

        Assert.Equal((3, 10, 95), (paged.CurrentPage, paged.PageSize, paged.TotalCount));
        Assert.True(paged.HasNextPage);
        Assert.Equal((1, 7, 7), (unpaged.CurrentPage, unpaged.PageSize, unpaged.TotalCount));
    }

    [Fact]
    public void FromSkipTake_NegativeTotalIsUnknown()
    {
        Pagination pagination = Pagination.FromSkipTake(0, 10, -1);

        Assert.True(pagination.IsUnknown);
        Assert.Equal((1, 10), (pagination.CurrentPage, pagination.PageSize));
    }
}
