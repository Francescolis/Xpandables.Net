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
namespace System.Handlers;

/// <summary>
/// Provides access to request dispatchers by their associated request type.
/// </summary>
/// <param name="dispatchers">The collection of request dispatchers to manage.</param>
public sealed class RequestDispatcherProvider(
	IEnumerable<IRequestDispatcher> dispatchers)
	: IRequestDispatcherProvider
{
	private readonly Dictionary<Type, IRequestDispatcher> _map =
		dispatchers.ToDictionary(d => d.RequestType);

	/// <inheritdoc/>
	public IRequestDispatcher? TryGetDispatcher(Type requestType)
	{
		ArgumentNullException.ThrowIfNull(requestType);

		_map.TryGetValue(requestType, out var dispatcher);
		return dispatcher;
	}
}
