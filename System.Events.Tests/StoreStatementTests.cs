using System.Data;
using System.Events.DomainEvents;
using System.Events.Tests.Support;

using Microsoft.Extensions.DependencyInjection;

namespace System.Events.Tests;

/// <summary>
/// The statements the event store sends: the version of a stream is read from its last row's version and status alone,
/// and a read honours its count.
/// </summary>
public sealed class StoreStatementTests : IDisposable
{
	private readonly SqliteEventsDatabase _database = new();

	public void Dispose() => _database.Dispose();

	/// <summary>The text of every command a repository sends.</summary>
	public sealed class Commands
	{
		public List<string> Texts { get; } = [];
	}

	public sealed class Recording(Commands commands) : IDataCommandInterceptor
	{
		public ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			lock (commands.Texts)
			{
				commands.Texts.Add(context.CommandText);
			}

			return default;
		}

		public ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default) => default;

		public ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default) => default;
	}

	private ServiceProvider Provider(Commands commands) => _database.CreateProvider(
		configure: services => services.AddSingleton(commands),
		configureData: data => data.AddInterceptor<Recording>());

	private static SqliteDeposited Deposit(Guid id) => new() { StreamId = id, Amount = 1m };

	[Fact]
	public async Task The_version_of_a_stream_is_read_from_one_row_without_its_event()
	{
		var commands = new Commands();
		await using ServiceProvider provider = Provider(commands);
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore events = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid id = Guid.CreateVersion7();
		await events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)] });
		commands.Texts.Clear();

		Assert.Equal(0, await events.GetStreamVersionAsync(id));
		await events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id)] });

		string[] reads = [.. commands.Texts.Where(text => text.StartsWith("SELECT", StringComparison.Ordinal))];
		Assert.Equal(2, reads.Length);
		Assert.All(reads, read =>
		{
			Assert.DoesNotContain("EventData", read, StringComparison.Ordinal);
			Assert.Contains("LIMIT", read, StringComparison.Ordinal);
		});
	}

	[Fact]
	public async Task A_read_of_a_stream_honours_its_count()
	{
		await using ServiceProvider provider = Provider(new Commands());
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IEventStore events = scope.ServiceProvider.GetRequiredService<IEventStore>();
		Guid id = Guid.CreateVersion7();
		await events.AppendToStreamAsync(new AppendRequest { StreamId = id, Events = [Deposit(id), Deposit(id), Deposit(id)] });

		Assert.Equal(new long[] { 1, 2 }, await VersionsAsync(1, 5));
		Assert.Equal(new long[] { 0, 1 }, await VersionsAsync(0, 2));
		Assert.Equal(new long[] { 0, 1, 2 }, await VersionsAsync(0, 0));

		async Task<long[]> VersionsAsync(long from, int count)
		{
			List<long> versions = [];
			await foreach (EnvelopeResult envelope in events.ReadStreamAsync(new ReadStreamRequest { StreamId = id, FromVersion = from, MaxCount = count }))
			{
				versions.Add(envelope.StreamVersion ?? -2);
			}

			return [.. versions];
		}
	}
}
