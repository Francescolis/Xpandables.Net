using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations.Schema;
using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

using System.Data.Tests.Support;

namespace System.Data.Tests;

[CollectionDefinition(nameof(DataTelemetryTests), DisableParallelization = true)]
public sealed class DataTelemetryCollection;

/// <summary>S5: one client span and one duration measurement per command, following the OpenTelemetry database conventions.</summary>
/// <remarks>Runs alone: activity and meter listeners are process-wide.</remarks>
[Collection(nameof(DataTelemetryTests))]
public sealed class DataTelemetryTests
{
	private const string Source = "Xpandables.Data";

	private static async Task<SqliteDb> CreateAsync() => await SqliteDb.CreateAsync(
		"CREATE TABLE Beacons (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)",
		"CREATE TABLE Flares (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL)");

	/// <summary>Records the spans of the test that creates it: those of its own trace.</summary>
	private sealed class Spans : IDisposable
	{
		private readonly ActivityListener _listener;
		private readonly Activity _test = new Activity(nameof(DataTelemetryTests)).Start();

		public Spans(Action<Activity>? onStarted = null)
		{
			ActivityTraceId trace = _test.TraceId;
			_listener = new ActivityListener
			{
				ShouldListenTo = source => source.Name == Source,
				Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
				ActivityStarted = activity =>
				{
					if (activity.TraceId == trace)
					{
						onStarted?.Invoke(activity);
					}
				},
				ActivityStopped = activity =>
				{
					if (activity.TraceId == trace)
					{
						Stopped.Add(activity);
					}
				},
			};
			ActivitySource.AddActivityListener(_listener);
		}

		public ConcurrentBag<Activity> Stopped { get; } = [];

		public void Dispose()
		{
			_listener.Dispose();
			_test.Stop();
		}
	}

	[Fact]
	public async Task EachCommand_EmitsOneClientSpan_WithTheAttributes()
	{
		await using SqliteDb db = await CreateAsync();
		using var spans = new Spans();
		DataRepository<Beacon> beacons = db.Repository<Beacon>();

		await beacons.InsertAsync(new Beacon { Id = 1, Name = "a" });
		_ = await beacons.QueryAsync(DataQuery.For<Beacon>().Build()).ToListAsync();

		Assert.Equal(2, spans.Stopped.Count);
		Assert.All(spans.Stopped, span =>
		{
			Assert.Equal(ActivityKind.Client, span.Kind);
			Assert.Equal("sqlite", span.GetTagItem("db.system.name"));
			Assert.Null(span.GetTagItem("db.query.text"));
		});
		Assert.Contains(spans.Stopped, span => Equals(span.GetTagItem("db.operation.name"), "INSERT"));
	}

	[Fact]
	public async Task EachCommand_RecordsOneDuration()
	{
		await using SqliteDb db = await CreateAsync();
		var measurements = new ConcurrentBag<double>();
		using var listener = new MeterListener
		{
			InstrumentPublished = (instrument, meterListener) =>
			{
				if (instrument.Meter.Name == Source && instrument.Name == "db.client.operation.duration")
				{
					meterListener.EnableMeasurementEvents(instrument);
				}
			},
		};
		listener.SetMeasurementEventCallback<double>((_, value, tags, _) =>
		{
			foreach (KeyValuePair<string, object?> tag in tags)
			{
				if (tag.Key == "db.collection.name" && Equals(tag.Value, "Beacons"))
				{
					measurements.Add(value);
				}
			}
		});
		listener.Start();

		await db.Repository<Beacon>().InsertAsync(new Beacon { Id = 1, Name = "a" });

		Assert.True(Assert.Single(measurements) >= 0);
	}

	[Fact]
	public async Task FailedCommand_SetsErrorType()
	{
		await using SqliteDb db = await CreateAsync();
		using var spans = new Spans();

		await Assert.ThrowsAnyAsync<SqliteException>(() => db.Repository<Beacon>().ExecuteAsync("INSERT INTO Missing VALUES (1)"));

		Activity span = Assert.Single(spans.Stopped);
		Assert.Equal(ActivityStatusCode.Error, span.Status);
		Assert.Equal(typeof(SqliteException).FullName, span.GetTagItem("error.type"));
	}

	[Fact]
	public async Task CommandText_IsRecordedOnlyWhenEnabled()
	{
		await using SqliteDb db = await CreateAsync();
		using var spans = new Spans();
		var chain = new DataCommandInterceptorChain([], telemetry: new DataTelemetryOptions { RecordCommandText = true });

		await db.Repository<Beacon>(chain).InsertAsync(new Beacon { Id = 1, Name = "a" });
		await db.Repository<Beacon>().InsertAsync(new Beacon { Id = 2, Name = "b" });

		Assert.Equal(1, spans.Stopped.Count(span => span.GetTagItem("db.query.text") is string text && text.StartsWith("INSERT", StringComparison.Ordinal)));
		Assert.Equal(1, spans.Stopped.Count(span => span.GetTagItem("db.query.text") is null));
	}

	[Fact]
	public async Task DefaultInterceptor_WithAListener_StillRecordsTheCommand()
	{
		await using SqliteDb db = await CreateAsync();
		using var spans = new Spans();

		await db.Repository<Beacon>().ExecuteAsync("DELETE FROM Beacons");

		Assert.Single(spans.Stopped);
	}

	[Fact]
	public async Task DefaultInterceptor_WithoutAListener_StillRunsTheCommands()
	{
		await using SqliteDb db = await CreateAsync();
		DataRepository<Flare> flares = db.Repository<Flare>();

		Assert.Equal(1, await flares.InsertAsync(new Flare { Id = 1, Name = "a" }));
		Assert.Single(await flares.QueryAsync(DataQuery.For<Flare>().Build()).ToListAsync());
		await Assert.ThrowsAnyAsync<SqliteException>(() => flares.ExecuteAsync("INSERT INTO Missing VALUES (1)"));
	}

	[Fact]
	public async Task EmptyChain_WithAListener_StillRecordsTheCommandText()
	{
		await using SqliteDb db = await CreateAsync();
		using var spans = new Spans();
		var chain = new DataCommandInterceptorChain([], telemetry: new DataTelemetryOptions { RecordCommandText = true });

		await db.Repository<Flare>(chain).InsertAsync(new Flare { Id = 1, Name = "a" });

		Activity span = Assert.Single(spans.Stopped);
		Assert.StartsWith("INSERT", Assert.IsType<string>(span.GetTagItem("db.query.text")), StringComparison.Ordinal);
	}

	private sealed class CountingInterceptor : DataCommandInterceptor
	{
		public int Executed;

		public override ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default)
		{
			Interlocked.Increment(ref Executed);
			return default;
		}
	}

	[Fact]
	public async Task InterceptorSubclass_WithoutAListener_IsStillNotified()
	{
		await using SqliteDb db = await CreateAsync();
		var counting = new CountingInterceptor();

		await db.Repository<Flare>(counting).InsertAsync(new Flare { Id = 1, Name = "a" });

		Assert.Equal(1, counting.Executed);
	}

	[Fact]
	public async Task DependencyInjectionRepository_RunsWithoutAListener_AndIsRecordedWithOne()
	{
		using var database = new SharedSqliteDatabase();
		var services = new ServiceCollection();
		services.AddXData(data => data.UseSqlite(database.ConnectionString).AddRepository<Note>());
		await using ServiceProvider provider = services.BuildServiceProvider();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IDataRepository<Note> notes = scope.ServiceProvider.GetRequiredService<IDataRepository<Note>>();

		Assert.Equal(1, await notes.InsertAsync(new Note { Id = 1, Text = "a" }));

		using var spans = new Spans();
		Assert.Equal(1, await notes.InsertAsync(new Note { Id = 2, Text = "b" }));
		Assert.NotEmpty(spans.Stopped);
	}

	[Fact]
	public async Task ThrowingActivityListener_DoesNotFailTheCommand()
	{
		await using SqliteDb db = await CreateAsync();
		using var spans = new Spans(_ => throw new InvalidOperationException("listener failed"));

		Assert.Equal(1, await db.Repository<Flare>().InsertAsync(new Flare { Id = 1, Name = "a" }));
	}
}

[Table("Beacons")]
[DataRecord]
public sealed class Beacon
{
	public int Id { get; set; }

	public string Name { get; set; } = "";
}

[Table("Flares")]
[DataRecord]
public sealed class Flare
{
	public int Id { get; set; }

	public string Name { get; set; } = "";
}
