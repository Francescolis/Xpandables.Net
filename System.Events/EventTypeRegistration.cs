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
namespace System.Events;

/// <summary>
/// The event types one assembly contributes to the <see cref="EventTypeRegistry"/>, internal events included.
/// </summary>
/// <remarks>
/// The generated <c>AddX{Assembly}CacheTypes()</c> of each project (package Xpandables.Generators) registers the
/// contribution of its assembly with <c>AddXEventTypes</c>; the registry merges every contribution. Each project thus
/// registers its own events, which another project could not name when they are internal.
/// </remarks>
public sealed class EventTypeRegistration
{
	/// <summary>
	/// Initializes a new instance of the <see cref="EventTypeRegistration"/> class.
	/// </summary>
	/// <param name="source">The contributing assembly: a second contribution of the same source is ignored.</param>
	/// <param name="types">The events, with their names, versions and aliases.</param>
	/// <exception cref="ArgumentException"><paramref name="source"/> is <see langword="null"/>, empty or white space.</exception>
	/// <exception cref="ArgumentNullException"><paramref name="types"/> is <see langword="null"/>.</exception>
	public EventTypeRegistration(string source, IReadOnlyList<EventTypeInfo> types)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(source);
		ArgumentNullException.ThrowIfNull(types);

		Source = source;
		Types = types;
	}

	/// <summary>Gets the contributing assembly.</summary>
	public string Source { get; }

	/// <summary>Gets the events, with their names, versions and aliases.</summary>
	public IReadOnlyList<EventTypeInfo> Types { get; }
}
