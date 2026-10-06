using System.Collections.Concurrent;

namespace Social.Api.Security;

/// <summary>The accounts deleted since the API started: their tokens are refused. One API instance only.</summary>
public sealed class DeletedAccounts
{
	private readonly ConcurrentDictionary<Guid, byte> _ids = new();

	public void Add(Guid id) => _ids[id] = 0;

	public bool Contains(Guid id) => _ids.ContainsKey(id);
}
