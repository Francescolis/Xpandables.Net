/*******************************************************************************
 * Copyright (C) 2025-2026 Kamersoft
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 * http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 *
********************************************************************************/
using System.Data;
using System.Events.Data;
using System.Events.DomainEvents;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace System.Events.IntegrationEvents;

/// <summary>
/// Deletes settled rows on a schedule (<see cref="EventRetentionOptions.Interval"/>): each registered
/// <see cref="IRetentionPurge"/>, batch after batch with <see cref="EventRetentionOptions.Pause"/> between two, on one
/// instance at a time (a lease row of <c>Event.EventSubscriptions</c> named <c>$retention:{schema}.{outbox}</c>, on the
/// database's clock).
/// </summary>
public sealed partial class EventRetentionService : BackgroundService
{
	/// <summary>The lease row's name: named after the outbox table the purge serves, since a subscription row's name is
	/// unique in the whole database, across every event store and service that shares the <c>Event</c> tables.</summary>
	internal static string LeaseName { get; } = LeaseNameOf(DataRecords.Get<DataEventOutbox>());

	private readonly IServiceScopeFactory _scopeFactory;
	private readonly IOptionsMonitor<EventRetentionOptions> _options;
	private readonly ILogger<EventRetentionService> _logger;
	private readonly TimeProvider _clock;
	private readonly string _owner = Guid.NewGuid().ToString("N");

	/// <summary>
	/// Initializes a new instance of the <see cref="EventRetentionService"/> class.
	/// </summary>
	/// <param name="scopeFactory">Creates the scope of each purge.</param>
	/// <param name="options">The retention options, read at each purge.</param>
	/// <param name="logger">Reports what was purged and the failures.</param>
	/// <param name="timeProvider">The clock of the schedule and the pauses; <see cref="TimeProvider.System"/> when
	/// <see langword="null"/>.</param>
	public EventRetentionService(
		IServiceScopeFactory scopeFactory,
		IOptionsMonitor<EventRetentionOptions> options,
		ILogger<EventRetentionService> logger,
		TimeProvider? timeProvider = null)
	{
		_scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
		_options = options ?? throw new ArgumentNullException(nameof(options));
		_logger = logger ?? throw new ArgumentNullException(nameof(logger));
		_clock = timeProvider ?? TimeProvider.System;
	}

	/// <summary>
	/// Runs one purge: takes the retention lease and, when this instance holds it, deletes the due rows of every
	/// <see cref="IRetentionPurge"/>.
	/// </summary>
	/// <param name="cancellationToken">A cancellation token that can be used to cancel the purge.</param>
	/// <returns><see langword="false"/> when another instance holds the lease: nothing was deleted.</returns>
	public async Task<bool> PurgeOnceAsync(CancellationToken cancellationToken = default)
	{
		EventRetentionOptions options = _options.CurrentValue;
		AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
		await using (scope.ConfigureAwait(false))
		{
			// F's lease statements: the row is created at the first purge (its position is unused), then taken or renewed
			// until database now + Interval when it is free, ours, or expired.
			var rows = new EventSubscriptionRows(scope.ServiceProvider.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork), _clock);
			if (await rows.TryAcquireAsync(LeaseName, _owner, options.Interval, static _ => Task.FromResult(EventPosition.Start), cancellationToken)
				.ConfigureAwait(false) is null)
			{
				LogLeaseHeldElsewhere(_logger);
				return false;
			}

			foreach (IRetentionPurge purge in scope.ServiceProvider.GetServices<IRetentionPurge>())
			{
				int total = 0;
				while (true)
				{
					int deleted = await purge.PurgeAsync(options.BatchSize, cancellationToken).ConfigureAwait(false);
					total += deleted;
					if (deleted < options.BatchSize)
					{
						break;
					}

					await Task.Delay(options.Pause, _clock, cancellationToken).ConfigureAwait(false);
				}

				if (total > 0)
				{
					LogPurged(_logger, total, purge.Name);
				}
			}

			return true;
		}
	}

	/// <inheritdoc />
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A failed purge is logged; the next one runs at the next interval.")]
	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		try
		{
			using var timer = new PeriodicTimer(_options.CurrentValue.Interval, _clock);
			do
			{
				try
				{
					_ = await PurgeOnceAsync(stoppingToken).ConfigureAwait(false);
				}
				catch (Exception exception) when (exception is not OperationCanceledException)
				{
					LogPurgeFailed(_logger, exception);
				}
			}
			while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
		}
		catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
		{
		}
	}

	/// <inheritdoc />
	/// <remarks>Releases the lease once the purge in progress ended, so that another instance takes over at once. The release
	/// is here rather than at the end of <see cref="ExecuteAsync"/>: a service stopped before its execution started never
	/// runs it, yet may hold the lease from an earlier <see cref="PurgeOnceAsync"/>.</remarks>
	public override async Task StopAsync(CancellationToken cancellationToken)
	{
		await base.StopAsync(cancellationToken).ConfigureAwait(false);
		await ReleaseLeaseAsync().ConfigureAwait(false);
	}

	// $retention:{schema}.{outbox}, or $retention:{outbox} for a table without a schema.
	private static string LeaseNameOf(DataRecordMetadata outbox) =>
		outbox.Schema is { Length: > 0 } schema ? $"$retention:{schema}.{outbox.Table}" : $"$retention:{outbox.Table}";

	// Stopping lets another instance take over at once instead of when the lease expires; a failure is logged, and the
	// lease then expires.
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Stopping must not fail on a release: the lease expires.")]
	private async Task ReleaseLeaseAsync()
	{
		try
		{
			AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
			await using (scope.ConfigureAwait(false))
			{
				await new EventSubscriptionRows(scope.ServiceProvider.GetRequiredKeyedService<IDataUnitOfWork>(EventStoreServiceKeys.UnitOfWork), _clock)
					.ReleaseAsync(LeaseName, _owner, CancellationToken.None)
					.ConfigureAwait(false);
			}
		}
		catch (Exception exception)
		{
			LogLeaseNotReleased(_logger, exception);
		}
	}

	[LoggerMessage(EventId = 1101, Level = LogLevel.Information, Message = "Retention purge deleted {Count} {Rows}")]
	private static partial void LogPurged(ILogger logger, int count, string rows);

	[LoggerMessage(EventId = 1102, Level = LogLevel.Debug, Message = "Retention purge skipped: another instance holds the lease")]
	private static partial void LogLeaseHeldElsewhere(ILogger logger);

	[LoggerMessage(EventId = 1103, Level = LogLevel.Error, Message = "Retention purge failed; it runs again at the next interval")]
	private static partial void LogPurgeFailed(ILogger logger, Exception exception);

	[LoggerMessage(EventId = 1104, Level = LogLevel.Warning, Message = "The retention lease could not be released; another instance takes over when it expires")]
	private static partial void LogLeaseNotReleased(ILogger logger, Exception exception);
}
