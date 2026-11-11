using System.Events.Data;
using System.Events.DomainEvents;
using System.Text.Json;

namespace System.Events.Tests;

/// <summary>The converters' behavior, pinned across the payload refactor.</summary>
public sealed class ConverterTests
{
	private static readonly EventConverterDomain Domain = new(new EventSerializer(
		new EventTypeRegistry([new EventTypeInfo(typeof(SqliteDeposited), nameof(SqliteDeposited), 1, [])]),
		new DefaultJsonSerializerContext(new JsonSerializerOptions { TypeInfoResolver = SqliteEventsJsonContext.Default }),
		[]));

	[Fact]
	public void Domain_RoundTrips()
	{
		var deposited = new SqliteDeposited { StreamId = Guid.CreateVersion7(), StreamVersion = 3, Amount = 4.5m };

		var read = (SqliteDeposited)Domain.ConvertDataToEvent(Domain.ConvertEventToData(deposited));

		Assert.Equal((deposited.EventId, deposited.StreamId, 3L, 4.5m), (read.EventId, read.StreamId, read.StreamVersion, read.Amount));
	}

	[Fact]
	public void Domain_MetadataOfThePrimitives_IsWrittenAsJsonValues()
	{
		var id = new Guid("0199b0a4-7c3e-7d2a-9f10-1a2b3c4d5e6f");
		IDomainEvent deposited = new SqliteDeposited { StreamId = Guid.CreateVersion7(), Amount = 1m }
			.WithMetadata("guid", id)
			.WithMetadata("dateTime", new DateTime(2026, 10, 6, 10, 30, 0, DateTimeKind.Utc))
			.WithMetadata("dateTimeOffset", new DateTimeOffset(2026, 10, 6, 12, 30, 0, TimeSpan.FromHours(2)))
			.WithMetadata("dateOnly", new DateOnly(2026, 10, 6))
			.WithMetadata("timeOnly", new TimeOnly(12, 30))
			.WithMetadata("timeSpan", TimeSpan.FromMinutes(90))
			.WithMetadata("char", 'x')
			.WithMetadata("byte", (byte)1)
			.WithMetadata("sbyte", (sbyte)-2)
			.WithMetadata("short", (short)-3)
			.WithMetadata("ushort", (ushort)4)
			.WithMetadata("uint", 5u)
			.WithMetadata("ulong", 6ul)
			.WithMetadata("double", 1.5);

		IDomainEvent read = Domain.ConvertDataToEvent(Domain.ConvertEventToData(deposited));

		var expected = new Dictionary<string, object?>
			{
				["guid"] = "0199b0a4-7c3e-7d2a-9f10-1a2b3c4d5e6f",
				["dateTime"] = "2026-10-06T10:30:00Z",
				["dateTimeOffset"] = "2026-10-06T12:30:00+02:00",
				["dateOnly"] = "2026-10-06",
				["timeOnly"] = "12:30:00",
				["timeSpan"] = "01:30:00",
				["char"] = "x",
				["byte"] = 1L,
				["sbyte"] = -2L,
				["short"] = -3L,
				["ushort"] = 4L,
				["uint"] = 5L,
				["ulong"] = 6L,
				["double"] = 1.5,
			};

		Assert.Equal(expected.Count, read.Metadata.Count);
		foreach ((string key, object? value) in expected)
		{
			Assert.Equal((key, value), (key, read.Metadata[key]));
		}
	}

	[Theory]
	[InlineData(10, 30, 5, 0)]
	[InlineData(10, 30, 5, 250)]
	public void Domain_MetadataTimeOnly_IsWrittenAsSystemTextJsonWritesIt(int hour, int minute, int second, int millisecond)
	{
		var time = new TimeOnly(hour, minute, second, millisecond);
		IDomainEvent deposited = new SqliteDeposited { StreamId = Guid.CreateVersion7(), Amount = 1m }.WithMetadata("t", time);

		IDomainEvent read = Domain.ConvertDataToEvent(Domain.ConvertEventToData(deposited));

		Assert.Equal(JsonSerializer.Serialize(time).Trim('"'), read.Metadata["t"]);
	}

	[Fact]
	public void Domain_UnknownEventName_ThrowsUnknownEventType()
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

		// An InvalidOperationException, which the converter lets through unwrapped, naming the stored name.
		Assert.Equal("Nope", Assert.Throws<UnknownEventTypeException>(() => Domain.ConvertDataToEvent(entity)).EventName);
	}
}
