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
********************************************************************************/using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace System.Data;

/// <summary>
/// The traces and metrics of Xpandables.Data: one client span and one <c>db.client.operation.duration</c> measurement
/// per command, with the OpenTelemetry database attributes. Nothing is created or recorded unless a listener asks.
/// </summary>
internal static class DataTelemetry
{
	internal const string Name = "Xpandables.Data";

	private static readonly string? _version = typeof(DataTelemetry).Assembly.GetName().Version?.ToString();

	internal static readonly ActivitySource Source = new(Name, _version);

	internal static readonly Meter Meter = new(Name, _version);

	internal static readonly Histogram<double> Duration = Meter.CreateHistogram<double>(
		"db.client.operation.duration", unit: "s", description: "Duration of database client operations.");

	/// <summary>Whether a span or the duration histogram has a listener: a command is observed only then.
	/// A listener attached while a command is starting may miss that one command.</summary>
	internal static bool IsObserved => Source.HasListeners() || Duration.Enabled;

	/// <summary>The <c>db.system.name</c> of a dialect (OpenTelemetry semantic conventions).</summary>
	internal static string SystemName(SqlDialect dialect) => dialect switch
	{
		SqlDialect.SqlServer => "microsoft.sql_server",
		SqlDialect.PostgreSql => "postgresql",
		SqlDialect.MySql => "mysql",
		SqlDialect.Oracle => "oracle.db",
		SqlDialect.SQLite => "sqlite",
		_ => "other_sql"
	};

	/// <summary>
	/// Starts the span of a command, or returns <see langword="null"/> when nothing listens. A listener that throws is
	/// traced and ignored: observing a command never changes its outcome.
	/// </summary>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A telemetry listener must not change the command's outcome.")]
	internal static Activity? StartCommand(DataCommandContext context, SqlDialect dialect, bool recordCommandText)
	{
		if (!Source.HasListeners())
		{
			return null;
		}

		try
		{
			var tags = new ActivityTagsCollection
			{
				["db.system.name"] = SystemName(dialect),
				["db.operation.name"] = context.OperationType.ToString(),
				["db.collection.name"] = context.EntityTypeName,
			};
			bool procedure = context.CommandType is CommandType.StoredProcedure;
			if (procedure)
			{
				tags["db.stored_procedure.name"] = context.CommandText;
			}
			else if (recordCommandText)
			{
				tags["db.query.text"] = context.CommandText;
			}

			return Source.StartActivity(ActivityKind.Client, tags: tags,
				name: $"{context.OperationType} {(procedure ? context.CommandText : context.EntityTypeName)}");
		}
		catch (Exception exception)
		{
			Trace.TraceWarning($"A telemetry listener of {Name} failed when a command started: {exception}");
			return null;
		}
	}

	/// <summary>
	/// Ends the span of a command and records its duration; <paramref name="failure"/> sets the error status and
	/// <c>error.type</c>. A listener that throws is traced and ignored.
	/// </summary>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A telemetry listener must not change the command's outcome.")]
	internal static void EndCommand(Activity? activity, DataCommandContext context, SqlDialect dialect, TimeSpan duration, Exception? failure)
	{
		// The histogram first, then the span: a listener failing on either does not skip the other.
		try
		{
			if (Duration.Enabled)
			{
				var tags = new TagList
				{
					{ "db.system.name", SystemName(dialect) },
					{ "db.operation.name", context.OperationType.ToString() },
					{ "db.collection.name", context.EntityTypeName },
				};
				if (failure is not null)
				{
					tags.Add("error.type", failure.GetType().FullName);
				}

				Duration.Record(duration.TotalSeconds, tags);
			}
		}
		catch (Exception exception)
		{
			Trace.TraceWarning($"A telemetry listener of {Name} failed when a command's duration was recorded: {exception}");
		}

		try
		{
			if (activity is not null)
			{
				if (failure is not null)
				{
					activity.SetStatus(ActivityStatusCode.Error, failure.GetType().FullName);
					activity.SetTag("error.type", failure.GetType().FullName);
				}

				activity.Dispose();
			}
		}
		catch (Exception exception)
		{
			Trace.TraceWarning($"A telemetry listener of {Name} failed when a command ended: {exception}");
		}
	}
}
