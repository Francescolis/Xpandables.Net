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
using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace System.Data;

/// <summary>The OpenTelemetry database attributes of one command, computed once when it is observed.</summary>
internal readonly record struct DataCommandTags(
	string SystemName,
	string? Operation,
	string? Collection,
	string? Namespace,
	string? ServerAddress,
	int? ServerPort)
{
	public static DataCommandTags For(in DataCommandContext context, SqlDialect dialect, DbConnection connection)
	{
		(string? address, int? port, string? instance) = DataTelemetry.Endpoint(dialect, connection.ConnectionString);
		string? database = connection.Database;
		string? databaseNamespace = string.IsNullOrEmpty(database) ? null
			: instance is null ? database
			: $"{instance}|{database}";
		return new(
			DataTelemetry.SystemName(dialect),
			DataTelemetry.OperationName(context),
			context.CollectionName,
			databaseNamespace,
			address,
			port);
	}
}

/// <summary>
/// The traces and metrics of Xpandables.Data, following the OpenTelemetry database conventions: one client span and one
/// <c>db.client.operation.duration</c> point per command, a span per commit and rollback. Nothing is created or recorded
/// unless a listener asks.
/// </summary>
internal static partial class DataTelemetry
{
	internal const string Name = "Xpandables.Data";

	private static readonly string? _version = typeof(DataTelemetry).Assembly.GetName().Version?.ToString();

	internal static readonly ActivitySource Source = new(Name, _version);

	internal static readonly Meter Meter = new(Name, _version);

	internal static readonly Histogram<double> Duration = Meter.CreateHistogram<double>(
		"db.client.operation.duration", unit: "s", description: "Duration of database client operations.");

	private static readonly string[] _operations = ["SELECT", "INSERT", "UPDATE", "DELETE", "MERGE"];

	private static readonly ConcurrentDictionary<string, (string? Address, int? Port, string? Instance)> _endpoints = new(StringComparer.Ordinal);

	/// <summary>Whether a span or the duration histogram has a listener: a command is observed only then.
	/// A listener attached while a command is starting may miss that one command.</summary>
	internal static bool IsObserved => Source.HasListeners() || Duration.Enabled;

	/// <summary>The <c>db.system.name</c> of a dialect.</summary>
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
	/// The <c>db.operation.name</c> of a command: <c>EXECUTE</c> for a procedure; for SQL text its first keyword after
	/// whitespace, parentheses and comments when it is <c>SELECT</c>, <c>INSERT</c>, <c>UPDATE</c>, <c>DELETE</c> or
	/// <c>MERGE</c>; otherwise none.
	/// </summary>
	internal static string? OperationName(in DataCommandContext context)
	{
		if (context.CommandType is CommandType.StoredProcedure)
		{
			return "EXECUTE";
		}

		ReadOnlySpan<char> text = context.CommandText.AsSpan();
		while (true)
		{
			text = text.TrimStart(" \t\r\n(");
			if (text.StartsWith("--", StringComparison.Ordinal))
			{
				int end = text.IndexOf('\n');
				text = end < 0 ? [] : text[(end + 1)..];
			}
			else if (text.StartsWith("/*", StringComparison.Ordinal))
			{
				int end = text[2..].IndexOf("*/", StringComparison.Ordinal);
				text = end < 0 ? [] : text[(end + 4)..];
			}
			else
			{
				break;
			}
		}

		int length = 0;
		while (length < text.Length && char.IsAsciiLetter(text[length]))
		{
			length++;
		}

		foreach (string operation in _operations)
		{
			if (text[..length].Equals(operation, StringComparison.OrdinalIgnoreCase))
			{
				return operation;
			}
		}

		return null;
	}

	/// <summary>The <c>db.collection.name</c> of a record type: its table, after its schema when it has one.</summary>
	internal static string? CollectionOf(Type recordType) =>
		DataRecords.TryGet(recordType, out DataRecordMetadata? metadata)
			? metadata.Schema is null ? metadata.Table : $"{metadata.Schema}.{metadata.Table}"
			: null;

	/// <summary>The <c>server.address</c> and <c>server.port</c> a connection string names, read once per connection string.</summary>
	internal static (string? Address, int? Port, string? Instance) Endpoint(SqlDialect dialect, string? connectionString)
	{
		if (dialect is SqlDialect.SQLite || string.IsNullOrEmpty(connectionString))
		{
			return default;
		}

		if (_endpoints.TryGetValue(connectionString, out (string? Address, int? Port, string? Instance) known))
		{
			return known;
		}

		(string? Address, int? Port, string? Instance) endpoint;
		try
		{
			endpoint = ParseEndpoint(dialect, new DbConnectionStringBuilder { ConnectionString = connectionString });
		}
		catch (ArgumentException)
		{
			endpoint = default;
		}

		// An application has a few connection strings; the cache is bounded all the same.
		if (_endpoints.Count < 256)
		{
			_ = _endpoints.TryAdd(connectionString, endpoint);
		}

		return endpoint;
	}

	private static (string? Address, int? Port, string? Instance) ParseEndpoint(SqlDialect dialect, DbConnectionStringBuilder settings)
	{
		switch (dialect)
		{
			case SqlDialect.SqlServer:
			{
				// [protocol:]host[\instance][,port]
				if (Setting(settings, "Data Source", "Server", "Address", "Addr", "Network Address") is not { } server)
				{
					return default;
				}

				int protocol = server.IndexOf(':', StringComparison.Ordinal);
				if (protocol is 2 or 3)
				{
					server = server[(protocol + 1)..];
				}

				int comma = server.IndexOf(',', StringComparison.Ordinal);
				int? port = comma >= 0 && int.TryParse(server.AsSpan(comma + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int given) ? given : null;
				string host = comma >= 0 ? server[..comma] : server;
				int instance = host.IndexOf('\\', StringComparison.Ordinal);

				// A named instance listens on a port the browser service assigns: unknown here unless the string gives it.
				return instance >= 0
					? (host[..instance], port, host[(instance + 1)..])
					: (host, port ?? 1433, null);
			}

			case SqlDialect.PostgreSql:
				return (First(Setting(settings, "Host", "Server")), Port(settings, 5432), null);

			case SqlDialect.MySql:
				return (First(Setting(settings, "Server", "Host", "Data Source", "Address", "Addr", "Network Address")), Port(settings, 3306), null);

			case SqlDialect.Oracle:
			{
				if (Setting(settings, "Data Source", "DataSource") is not { } source)
				{
					return default;
				}

				if (OracleHost().Match(source) is { Success: true } host)
				{
					Match port = OraclePort().Match(source);
					return (host.Groups[1].Value,
						port.Success && int.TryParse(port.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int given) ? given : 1521,
						null);
				}

				// Easy connect, [//]host[:port][/service]; a bare name is a TNS alias, whose host only tnsnames.ora knows.
				if (!source.StartsWith("//", StringComparison.Ordinal) && source.AsSpan().IndexOfAny(':', '/') < 0)
				{
					return default;
				}

				string address = source.StartsWith("//", StringComparison.Ordinal) ? source[2..] : source;
				int slash = address.IndexOf('/', StringComparison.Ordinal);
				if (slash >= 0)
				{
					address = address[..slash];
				}

				int colon = address.LastIndexOf(':', StringComparison.Ordinal);
				return colon >= 0 && int.TryParse(address.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int easyPort)
					? (address[..colon], easyPort, null)
					: (address, 1521, null);
			}

			default:
				return default;
		}
	}

	private static string? Setting(DbConnectionStringBuilder settings, params ReadOnlySpan<string> keys)
	{
		foreach (string key in keys)
		{
			if (settings.TryGetValue(key, out object? value) && value is string text && !string.IsNullOrWhiteSpace(text))
			{
				return text.Trim();
			}
		}

		return null;
	}

	private static string? First(string? hosts) => hosts?.Split(',')[0].Trim();

	private static int Port(DbConnectionStringBuilder settings, int defaultPort) =>
		Setting(settings, "Port") is { } text && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int port) ? port : defaultPort;

	[GeneratedRegex(@"HOST\s*=\s*([^)\s]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
	private static partial Regex OracleHost();

	[GeneratedRegex(@"PORT\s*=\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
	private static partial Regex OraclePort();

	/// <summary>
	/// Starts the span of a command, or returns <see langword="null"/> when nothing listens. A listener that throws is
	/// traced and ignored: observing a command never changes its outcome.
	/// </summary>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A telemetry listener must not change the command's outcome.")]
	internal static Activity? StartCommand(in DataCommandContext context, in DataCommandTags tags, bool recordCommandText)
	{
		if (!Source.HasListeners())
		{
			return null;
		}

		try
		{
			var attributes = new ActivityTagsCollection { ["db.system.name"] = tags.SystemName };
			AddIfKnown(attributes, "db.operation.name", tags.Operation);
			AddIfKnown(attributes, "db.collection.name", tags.Collection);
			AddIfKnown(attributes, "db.namespace", tags.Namespace);
			AddIfKnown(attributes, "server.address", tags.ServerAddress);
			if (tags.ServerPort is int port)
			{
				attributes["server.port"] = port;
			}

			bool procedure = context.CommandType is CommandType.StoredProcedure;
			if (procedure)
			{
				attributes["db.stored_procedure.name"] = context.CommandText;
			}
			else if (recordCommandText)
			{
				attributes["db.query.text"] = context.CommandText;
			}

			// {operation} {target}, else {target}, else {db.system.name} (OpenTelemetry database span names).
			string name = procedure ? $"EXECUTE {context.CommandText}"
				: (tags.Operation, tags.Collection) switch
				{
					({ } operation, { } collection) => $"{operation} {collection}",
					({ } operation, null) => operation,
					(null, { } collection) => collection,
					_ => tags.SystemName,
				};
			return Source.StartActivity(ActivityKind.Client, tags: attributes, name: name);
		}
		catch (Exception exception)
		{
			Trace.TraceWarning($"A telemetry listener of {Name} failed when a command started: {exception}");
			return null;
		}
	}

	/// <summary>
	/// Ends the span of a command and records its duration; <paramref name="failure"/> sets the error status, <c>error.type</c>
	/// and <c>db.response.status_code</c>. A listener that throws is traced and ignored.
	/// </summary>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A telemetry listener must not change the command's outcome.")]
	internal static void EndCommand(Activity? activity, in DataCommandTags tags, TimeSpan duration, Exception? failure, string? statusCode)
	{
		// The histogram first, then the span: a listener failing on either does not skip the other.
		try
		{
			if (Duration.Enabled)
			{
				var measured = new TagList { { "db.system.name", tags.SystemName } };
				if (tags.Operation is not null)
				{
					measured.Add("db.operation.name", tags.Operation);
				}

				if (tags.Collection is not null)
				{
					measured.Add("db.collection.name", tags.Collection);
				}

				if (tags.Namespace is not null)
				{
					measured.Add("db.namespace", tags.Namespace);
				}

				if (tags.ServerAddress is not null)
				{
					measured.Add("server.address", tags.ServerAddress);
				}

				if (tags.ServerPort is int port)
				{
					measured.Add("server.port", port);
				}

				if (failure is not null)
				{
					measured.Add("error.type", failure.GetType().FullName);
					if (statusCode is not null)
					{
						measured.Add("db.response.status_code", statusCode);
					}
				}

				Duration.Record(duration.TotalSeconds, measured);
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
					if (statusCode is not null)
					{
						activity.SetTag("db.response.status_code", statusCode);
					}
				}

				activity.Dispose();
			}
		}
		catch (Exception exception)
		{
			Trace.TraceWarning($"A telemetry listener of {Name} failed when a command ended: {exception}");
		}
	}

	/// <summary>Starts the span of a commit or a rollback (<paramref name="operation"/>: <c>COMMIT</c>, <c>ROLLBACK</c>), or <see langword="null"/>.</summary>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A telemetry listener must not change the transaction's outcome.")]
	internal static Activity? StartTransaction(string operation, SqlDialect? dialect)
	{
		if (!Source.HasListeners())
		{
			return null;
		}

		try
		{
			var attributes = new ActivityTagsCollection { ["db.operation.name"] = operation };
			if (dialect is SqlDialect known)
			{
				attributes["db.system.name"] = SystemName(known);
			}

			return Source.StartActivity(ActivityKind.Client, tags: attributes, name: operation);
		}
		catch (Exception exception)
		{
			Trace.TraceWarning($"A telemetry listener of {Name} failed when a {operation} started: {exception}");
			return null;
		}
	}

	/// <summary>Ends the span of a commit or a rollback.</summary>
	[Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types",
		Justification = "A telemetry listener must not change the transaction's outcome.")]
	internal static void EndTransaction(Activity? activity, Exception? failure)
	{
		try
		{
			if (activity is null)
			{
				return;
			}

			if (failure is not null)
			{
				activity.SetStatus(ActivityStatusCode.Error, failure.GetType().FullName);
				activity.SetTag("error.type", failure.GetType().FullName);
			}

			activity.Dispose();
		}
		catch (Exception exception)
		{
			Trace.TraceWarning($"A telemetry listener of {Name} failed when a transaction ended: {exception}");
		}
	}

	private static void AddIfKnown(ActivityTagsCollection attributes, string name, string? value)
	{
		if (value is not null)
		{
			attributes[name] = value;
		}
	}
}
