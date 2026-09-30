using System.Events.Data;
using System.Events.DomainEvents;
using System.Text.Json;

namespace System.Events.Tests;

/// <summary>The converters' behavior, pinned across the payload refactor.</summary>
public sealed class ConverterTests
{
	private static readonly EventConverterDomain Domain = new(
		new CacheTypeResolver(new Dictionary<string, Type> { [nameof(SqliteDeposited)] = typeof(SqliteDeposited) }),
		new DefaultJsonSerializerContext(new JsonSerializerOptions { TypeInfoResolver = SqliteEventsJsonContext.Default }));

	[Fact] // guard
	public void Domain_RoundTrips()
	{
		var deposited = new SqliteDeposited { StreamId = Guid.CreateVersion7(), StreamVersion = 3, Amount = 4.5m };

		var read = (SqliteDeposited)Domain.ConvertDataToEvent(Domain.ConvertEventToData(deposited));

		Assert.Equal((deposited.EventId, deposited.StreamId, 3L, 4.5m), (read.EventId, read.StreamId, read.StreamVersion, read.Amount));
	}

	[Fact] // guard
	public void Domain_UnknownEventName_ThrowsInvalidOperation()
	{
		DataEventDomain written = Domain.ConvertEventToData(new SqliteDeposited { StreamId = Guid.CreateVersion7(), Amount = 1m });
		var entity = new DataEventDomain
		{
			KeyId = written.KeyId,
			StreamId = written.StreamId,
			StreamName = written.StreamName,
			StreamVersion = written.StreamVersion,
			EventName = "Nope",
			EventData = written.EventData,
		};

		Assert.Throws<InvalidOperationException>(() => Domain.ConvertDataToEvent(entity));
	}
}
