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

using Microsoft.Extensions.Logging;

namespace System.Events.Tests.Support;

/// <summary>A logger provider that keeps every entry with the values of the scopes open when it was written.</summary>
internal sealed class ScopeCapturingLoggerProvider : ILoggerProvider, ISupportExternalScope
{
	private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

	public ConcurrentQueue<(LogLevel Level, string Message, Dictionary<string, object?> Scope)> Entries { get; } = new();

	public ILogger CreateLogger(string categoryName) => new ScopeLogger(this);

	public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

	public void Dispose()
	{
	}

	private sealed class ScopeLogger(ScopeCapturingLoggerProvider owner) : ILogger
	{
		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => owner._scopes.Push(state);

		public bool IsEnabled(LogLevel logLevel) => true;

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
		{
			var scope = new Dictionary<string, object?>(StringComparer.Ordinal);
			owner._scopes.ForEachScope(static (value, values) =>
			{
				if (value is IEnumerable<KeyValuePair<string, object?>> pairs)
				{
					foreach (KeyValuePair<string, object?> pair in pairs)
					{
						values[pair.Key] = pair.Value;
					}
				}
			}, scope);
			owner.Entries.Enqueue((logLevel, formatter(state, exception), scope));
		}
	}
}
