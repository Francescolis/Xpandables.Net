using System.Data;

using Social.Api.Persistence;

namespace Social.Api.Projections;

internal static class Names
{
	/// <summary>The name of a user, read in the current transaction.</summary>
	public static async Task<string> OfAsync(this IDataRepository<UserRow> users, Guid id, CancellationToken cancellationToken)
	{
		UserRow? user = await users.QuerySingleOrDefaultAsync(DataQuery.For<UserRow>().Where(row => row.Id == id).Build(), cancellationToken).ConfigureAwait(false);
		return user?.Name ?? string.Empty;
	}
}
