namespace Social.Api.Features;

internal static class Paging
{
	public const int DefaultSize = 20;
	public const int MaxSize = 100;

	/// <summary>One page of a keyset-paged list: the continuation token is the key of the last item when the page is
	/// full, and the next page starts after it.</summary>
	public static IAsyncPagedEnumerable<T> Page<T>(IReadOnlyList<T> items, int pageSize, long total, Func<T, Guid> key)
	{
		string? continuation = items.Count == pageSize ? key(items[^1]).ToString() : null;
		Pagination pagination = Pagination.Create(pageSize, currentPage: 1, continuation, checked((int)total));
		return items.ToAsyncEnumerable().ToAsyncPagedEnumerable(pagination);
	}
}
