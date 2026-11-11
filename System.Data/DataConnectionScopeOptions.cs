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
using System.Data.Common;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace System.Data;

/// <summary>
/// How the scopes of one database run their commands. <c>DataBuilder</c> fills one per database and hands it to every
/// scope of that database, those of <see cref="IDataConnectionScopeFactoryProvider"/> for its named connection included.
/// </summary>
/// <remarks>A scope reads the options when it creates a command: set them at startup, before the first scope.</remarks>
public sealed class DataConnectionScopeOptions
{
	private TimeSpan? _commandTimeout;
	private DataConnectionRelease _connectionRelease;

	/// <summary>The options of a scope created without any: no hook, the provider's timeout.</summary>
	internal static DataConnectionScopeOptions Default { get; } = new();

	/// <summary>
	/// Gets or sets the action that configures every command of the scope once its transaction and timeout are set
	/// (<c>DataBuilder.ConfigureCommands</c>); see <see cref="DataConnectionScope.CreateCommand()"/>.
	/// </summary>
	public Action<DbCommand>? ConfigureCommand { get; set; }

	/// <summary>
	/// Gets or sets the timeout of every command and every batch of the scope (<c>DataBuilder.CommandTimeout</c>), rounded up
	/// to whole seconds; <see cref="TimeSpan.Zero"/> waits without limit; <see langword="null"/> (the default) keeps the
	/// provider's own.
	/// </summary>
	/// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
	public TimeSpan? CommandTimeout
	{
		get => _commandTimeout;
		set => _commandTimeout = value is { } timeout && timeout < TimeSpan.Zero
			? throw new ArgumentOutOfRangeException(nameof(value), timeout, "A command timeout cannot be negative.")
			: value;
	}

	/// <summary>
	/// Gets or sets when the scope gives the connection it opened back to the pool (<c>DataBuilder.ConnectionRelease</c>).
	/// Defaults to <see cref="DataConnectionRelease.AfterCommand"/>. A connection handed to the scope already open is never
	/// closed before the scope is disposed, nor is a connection to a database that lives only with it
	/// (<see cref="SqlDialectDefinition.KeepsConnectionOpen"/>, a private in-memory SQLite database).
	/// </summary>
	/// <exception cref="ArgumentOutOfRangeException">The value is not a <see cref="DataConnectionRelease"/> member.</exception>
	public DataConnectionRelease ConnectionRelease
	{
		get => _connectionRelease;
		set => _connectionRelease = Enum.IsDefined(value)
			? value
			: throw new ArgumentOutOfRangeException(nameof(ConnectionRelease), value, "Unknown connection release: AfterCommand or OnDispose.");
	}

	/// <summary>
	/// Gets or sets the logger factory of the scope's transactions: a callback run after a commit that fails is logged at
	/// <see cref="LogLevel.Error"/>. <c>DataBuilder</c> sets the container's; <see langword="null"/> traces the failure.
	/// </summary>
	public ILoggerFactory? LoggerFactory { get; set; }

	/// <summary>Gets how the scope retries a transient failure (<c>DataBuilder.ConfigureRetry</c>).</summary>
	public DataRetryOptions Retry { get; } = new();

	/// <summary>Gets or sets the clock of the retry delays. Defaults to <see cref="TimeProvider.System"/>; <c>DataBuilder</c>
	/// sets the container's <see cref="System.TimeProvider"/> when one is registered.</summary>
	public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

	/// <summary>The database's own dialect definition (<c>DataBuilder.UseSqlDialect</c>) for the scopes
	/// <see cref="IDataConnectionScopeFactoryProvider"/> creates for its named connection; <see langword="null"/> for the
	/// built-in one.</summary>
	internal SqlDialectDefinition? Definition { get; set; }

	/// <summary>A copy of these options with the services of <paramref name="services"/>.</summary>
	internal DataConnectionScopeOptions Resolve(IServiceProvider services)
	{
		var resolved = new DataConnectionScopeOptions();
		ResolveInto(resolved, services);
		return resolved;
	}

	/// <summary>Copies these options into <paramref name="target"/>, with the services of <paramref name="services"/>.</summary>
	internal void ResolveInto(DataConnectionScopeOptions target, IServiceProvider services)
	{
		CopyTo(target);
		target.LoggerFactory = LoggerFactory ?? services.GetService<ILoggerFactory>();
		target.TimeProvider = services.GetService<TimeProvider>() ?? TimeProvider;
	}

	/// <summary>Copies these options into <paramref name="target"/> (the named options of the provider's scopes).</summary>
	internal void CopyTo(DataConnectionScopeOptions target)
	{
		target.ConfigureCommand = ConfigureCommand;
		target.CommandTimeout = CommandTimeout;
		target.ConnectionRelease = ConnectionRelease;
		Retry.CopyTo(target.Retry);
		target.TimeProvider = TimeProvider;
		target.Definition = Definition;
	}

	/// <summary>The seconds of <see cref="DbCommand.CommandTimeout"/> for <paramref name="timeout"/>: rounded up; 0 waits without limit.</summary>
	internal static int Seconds(TimeSpan timeout) => (int)Math.Min(int.MaxValue, Math.Ceiling(timeout.TotalSeconds));
}
