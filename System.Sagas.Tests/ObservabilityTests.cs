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
using System.Diagnostics.Metrics;
using System.Sagas.Tests.Support;
using System.Text.RegularExpressions;

using Microsoft.Extensions.DependencyInjection;

namespace System.Sagas.Tests;

/// <summary>
/// The dashboards and alert rules of <c>Samples/observability</c> query only metrics the libraries emit: every
/// <c>xpandables_*</c> name they use is an instrument of Xpandables.Sagas or Xpandables.Events after Prometheus's default
/// OTLP translation (dots to underscores, a unit suffix for seconds, <c>_total</c> for counters), or one of their labels.
/// </summary>
public sealed partial class ObservabilityTests : IDisposable
{
	// The attributes the libraries tag their measurements with, as Prometheus labels.
	private static readonly HashSet<string> Labels = new(StringComparer.Ordinal)
	{
		"xpandables_saga_name", "xpandables_saga_step", "xpandables_saga_status", "xpandables_saga_end",
		"xpandables_event_name", "xpandables_event_consumer", "xpandables_events_status",
	};

	private readonly SagaSqliteHost _host = new();

	public void Dispose() => _host.Dispose();

	[Fact]
	public async Task TheDashboardsAndAlerts_QueryEmittedMetricsOnly()
	{
		// A whole saga flow, so that every telemetry class of both libraries exists.
		await using (ServiceProvider provider = _host.CreateProvider())
		{
			await SagaSqliteHost.EnqueueAsync(provider, new OrderPlaced { OrderId = Guid.CreateVersion7(), Total = 1m });
			await SagaSqliteHost.RelayAsync(provider);
		}

		HashSet<string> metrics = EmittedPrometheusNames();
		Assert.Contains("xpandables_sagas_started_total", metrics);
		Assert.Contains("xpandables_sagas_duration_seconds", metrics);
		Assert.Contains("xpandables_events_outbox_rows", metrics);

		string observability = Path.Combine(RepositoryRoot(), "Samples", "observability");
		string[] files =
		[
			.. Directory.GetFiles(Path.Combine(observability, "grafana", "dashboards"), "*.json"),
			Path.Combine(observability, "prometheus", "xpandables-alerts.yml"),
		];
		Assert.Equal(3, files.Length);

		var unknown = new List<string>();
		foreach (string file in files)
		{
			foreach (Match match in PrometheusName().Matches(await File.ReadAllTextAsync(file)))
			{
				string name = match.Value;
				string metric = name.EndsWith("_bucket", StringComparison.Ordinal) ? name[..^"_bucket".Length]
					: name.EndsWith("_sum", StringComparison.Ordinal) ? name[..^"_sum".Length]
					: name.EndsWith("_count", StringComparison.Ordinal) ? name[..^"_count".Length]
					: name;
				if (!metrics.Contains(metric) && !Labels.Contains(name))
				{
					unknown.Add($"{Path.GetFileName(file)}: {name}");
				}
			}
		}

		Assert.Empty(unknown);
	}

	/// <summary>The instruments of both meters, named as Prometheus stores them.</summary>
	private static HashSet<string> EmittedPrometheusNames()
	{
		var names = new HashSet<string>(StringComparer.Ordinal);
		using var listener = new MeterListener
		{
			InstrumentPublished = (instrument, meterListener) =>
			{
				if (instrument.Meter.Name is "Xpandables.Sagas" or "Xpandables.Events")
				{
					_ = names.Add(Translate(instrument));
				}
			},
		};
		listener.Start();
		return names;
	}

	// Prometheus's default translation (UnderscoreEscapingWithSuffixes): annotations in braces add no suffix, "s" adds
	// "_seconds"; a monotonic counter ends in "_total".
	private static string Translate(Instrument instrument)
	{
		string name = instrument.Name.Replace('.', '_');
		if (instrument.Unit == "s")
		{
			name += "_seconds";
		}

		return instrument is Counter<long> or ObservableCounter<long> ? name + "_total" : name;
	}

	private static string RepositoryRoot()
	{
		for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
		{
			if (File.Exists(Path.Combine(directory.FullName, "Xpandables.Net.slnx")))
			{
				return directory.FullName;
			}
		}

		throw new InvalidOperationException("The repository root was not found.");
	}

	[GeneratedRegex(@"\bxpandables_[a-z_]+\b")]
	private static partial Regex PrometheusName();
}
