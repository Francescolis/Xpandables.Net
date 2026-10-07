using System.Data;

using Social.Api.Persistence;

namespace Social.Api.Projections;

/// <summary>The names of the users a request read, kept for its projections: a name read with the accounts' lock is not
/// read again in the same transaction.</summary>
public sealed class UserNames(IDataRepository<UserRow> users)
{
	private readonly Dictionary<Guid, string> _names = [];

	public void Remember(Guid id, string name) => _names[id] = name;

	public async Task<string> OfAsync(Guid id, CancellationToken cancellationToken)
	{
		if (_names.TryGetValue(id, out string? name))
		{
			return name;
		}

		UserRow? user = await users.QuerySingleOrDefaultAsync(DataQuery.For<UserRow>().Where(row => row.Id == id).Build(), cancellationToken).ConfigureAwait(false);
		return user?.Name ?? string.Empty;
	}
}
