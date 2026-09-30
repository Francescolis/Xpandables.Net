using System.Data.Tests.Support;
using System.Diagnostics;
using System.Diagnostics.Metrics;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace System.Data.Tests;

/// <summary>Interceptors and telemetry closed by System.Data D4 (backlog M3, M7, M8).</summary>
public sealed class DataTelemetryFinalisationTests
{
	private static Task<SqliteDb> NotesAsync() =>
		SqliteDb.CreateAsync("CREATE TABLE Notes (Id INTEGER PRIMARY KEY, Text TEXT NOT NULL)", "INSERT INTO Notes (Id, Text) VALUES (1, 'a'), (2, 'b')");

	[Fact] // M3
	public void FlatInterceptor_AfterAddXData_KeepsTheTelemetryOptions()
	{
		var services = new ServiceCollection();
		services.AddXData(data => data
			.UseDataSource(SqliteFactory.Instance.CreateDataSource("Data Source=:memory:"), SqlDialect.SQLite)
			.AddInterceptor<RecordingInterceptor>()
			.ConfigureTelemetry(options => options.RecordCommandText = true));
		services.AddXDataCommandInterceptor<SecondInterceptor>();
		using ServiceProvider provider = services.BuildServiceProvider();

		var chain = Assert.IsType<DataCommandInterceptorChain>(provider.GetRequiredService<IDataCommandInterceptor>());
		Assert.True(chain.Telemetry.RecordCommandText);
	}

	[Fact] // M7
	public async Task Reader_EndsItsCommand_WhenTheReaderCloses()
	{
		await using SqliteDb db = await NotesAsync();
		var interceptor = new RecordingInterceptor();
		IAsyncEnumerator<Note> rows = db.Repository<Note>(interceptor).QueryAsync(DataQuery.For<Note>().Build()).GetAsyncEnumerator();
		await using (rows)
		{
			Assert.True(await rows.MoveNextAsync());
			Assert.Equal(0, interceptor.Executed);                   // still reading

			while (await rows.MoveNextAsync())
			{
			}

			Assert.Equal(1, interceptor.Executed);
		}

		Assert.Equal(1, interceptor.Executed);
	}

	[Fact] // Review Focus 5
	public async Task Reader_AbandonedMidStream_EndsTheCommandOnce()
	{
		await using SqliteDb db = await NotesAsync();
		var interceptor = new RecordingInterceptor();

		await foreach (Note _ in db.Repository<Note>(interceptor).QueryAsync(DataQuery.For<Note>().Build()))
		{
			break;
		}

		Assert.Equal(1, interceptor.Executed);
		Assert.Equal(0, interceptor.Failed);
	}

	[Fact] // M7: a failure while reading
	public async Task Reader_FailingWhileReading_ReportsTheFailure()
	{
		await using SqliteDb db = await NotesAsync();
		var interceptor = new RecordingInterceptor();
		using var cancel = new CancellationTokenSource();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
		{
			await foreach (Note _ in db.Repository<Note>(interceptor).QueryAsync(DataQuery.For<Note>().Build(), cancel.Token))
			{
				await cancel.CancelAsync();
			}
		});

		Assert.Equal(1, interceptor.Failed);
		Assert.Equal(0, interceptor.Executed);
	}

	[Fact] // M8
	public async Task ThrowingActivityListener_DoesNotSkipTheDurationHistogram()
	{
		// Scoped to an entity no other test uses: a throwing listener hides the stop from the listeners after it.
		using var listener = new ActivityListener
		{
			ShouldListenTo = source => source.Name == "Xpandables.Data",
			Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
			ActivityStopped = activity =>
			{
				if (Equals(activity.GetTagItem("db.collection.name"), nameof(Gauge)))
				{
					throw new InvalidOperationException("listener failed");
				}
			},
		};
		ActivitySource.AddActivityListener(listener);
		int recorded = 0;
		using var meter = new MeterListener
		{
			InstrumentPublished = (instrument, meterListener) =>
			{
				if (instrument.Meter.Name == "Xpandables.Data")
				{
					meterListener.EnableMeasurementEvents(instrument);
				}
			},
		};
		meter.SetMeasurementEventCallback<double>((_, _, tags, _) =>
		{
			foreach (KeyValuePair<string, object?> tag in tags)
			{
				if (tag.Key == "db.collection.name" && Equals(tag.Value, nameof(Gauge)))
				{
					_ = Interlocked.Increment(ref recorded);
				}
			}
		});
		meter.Start();
		await using SqliteDb db = await SqliteDb.CreateAsync("CREATE TABLE Gauges (Id INTEGER PRIMARY KEY)");

		_ = await db.Repository<Gauge>().CountAsync(DataQuery.For<Gauge>().Build());

		Assert.True(Volatile.Read(ref recorded) >= 1);
	}

	private class RecordingInterceptor : DataCommandInterceptor
	{
		private int _executed;
		private int _failed;

		public int Executed => Volatile.Read(ref _executed);

		public int Failed => Volatile.Read(ref _failed);

		public override ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default)
		{
			_ = Interlocked.Increment(ref _executed);
			return ValueTask.CompletedTask;
		}

		public override ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default)
		{
			_ = Interlocked.Increment(ref _failed);
			return ValueTask.CompletedTask;
		}
	}

	private sealed class SecondInterceptor : RecordingInterceptor;
}

[System.ComponentModel.DataAnnotations.Schema.Table("Gauges")]
[DataRecord]
public sealed class Gauge
{
	public int Id { get; set; }
}
