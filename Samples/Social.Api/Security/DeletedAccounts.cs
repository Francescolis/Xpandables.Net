using System.Collections.Concurrent;

using Microsoft.Extensions.Options;

using Npgsql;

namespace Social.Api.Security;

/// <summary>The accounts deleted within a token lifetime: their tokens are refused. Filled at startup from the stored
/// deletions, so a restart keeps refusing them; an entry older than a token lifetime is useless (every token issued
/// before the deletion has expired) and is dropped. One API instance only.</summary>
public sealed class DeletedAccounts(IOptions<SecurityOptions> options, TimeProvider clock)
{
	private const string Recent = """
		SELECT "StreamId", "CreatedOn" FROM "Event"."EventDomain"
		WHERE "EventName" = 'Social.AccountDeleted.v1' AND "CreatedOn" > $1
		""";

	private readonly ConcurrentDictionary<Guid, DateTimeOffset> _ids = new();
	private readonly TimeSpan _lifetime = options.Value.TokenLifetime;

	public void Add(Guid id, DateTimeOffset deletedOn)
	{
		_ids[id] = deletedOn;
		if (_ids.Count % 1024 == 0)
		{
			DateTimeOffset expired = clock.GetUtcNow() - _lifetime;
			foreach ((Guid old, DateTimeOffset on) in _ids)
			{
				if (on < expired)
				{
					_ = _ids.TryRemove(old, out _);
				}
			}
		}
	}

	public bool Contains(Guid id) => _ids.TryGetValue(id, out DateTimeOffset on) && on >= clock.GetUtcNow() - _lifetime;

	public async Task LoadAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
	{
		await using NpgsqlCommand command = dataSource.CreateCommand(Recent);
		_ = command.Parameters.AddWithValue((clock.GetUtcNow() - _lifetime).UtcDateTime);
		await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
		while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
		{
			Add(reader.GetGuid(0), reader.GetFieldValue<DateTimeOffset>(1));
		}
	}
}
