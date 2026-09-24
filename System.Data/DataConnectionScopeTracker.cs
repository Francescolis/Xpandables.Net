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
namespace System.Data;

/// <summary>
/// Holds the connection scopes created for repositories registered with a scope factory, and releases them
/// with the container scope that resolved those repositories.
/// </summary>
/// <remarks>Registered as a scoped service; the container disposes it at the end of its scope. A scope created
/// from the root provider (a singleton repository) is released when the provider is.</remarks>
internal sealed class DataConnectionScopeTracker : IDisposable, IAsyncDisposable
{
	private readonly Lock _sync = new();
	private List<IDataConnectionScope>? _scopes = [];

	/// <summary>
	/// Records <paramref name="scope"/> for release, and returns it.
	/// </summary>
	public IDataConnectionScope Track(IDataConnectionScope scope)
	{
		ArgumentNullException.ThrowIfNull(scope);

		lock (_sync)
		{
			ObjectDisposedException.ThrowIf(_scopes is null, this);
			_scopes.Add(scope);
		}

		return scope;
	}

	public void Dispose()
	{
		foreach (IDataConnectionScope scope in TakeAll())
		{
			scope.Dispose();
		}
	}

	public async ValueTask DisposeAsync()
	{
		foreach (IDataConnectionScope scope in TakeAll())
		{
			await scope.DisposeAsync().ConfigureAwait(false);
		}
	}

	private List<IDataConnectionScope> TakeAll()
	{
		lock (_sync)
		{
			List<IDataConnectionScope> scopes = _scopes ?? [];
			_scopes = null;
			return scopes;
		}
	}
}
