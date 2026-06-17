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
/// Provides access to request dispatchers based on request type.
/// </summary>
public interface IRequestDispatcherProvider
{
	/// <summary>
	/// Attempts to retrieve a dispatcher for the specified request type.
	/// </summary>
	/// <param name="requestType">The type of the request for which to retrieve a dispatcher.</param>
	/// <returns>The dispatcher for the specified request type, or <see langword="null"/> if no dispatcher is found.</returns>
	IRequestDispatcher? TryGetDispatcher(Type requestType);
}
