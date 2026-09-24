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

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace System.Generators;

/// <summary>
/// A source location a cached model can hold: path and spans only, no syntax tree.
/// </summary>
/// <remarks>A <see cref="Location"/> keeps its syntax tree alive and is not equal across runs, so a model that
/// holds one defeats caching.</remarks>
internal readonly record struct LocationInfo(string FilePath, TextSpan TextSpan, LinePositionSpan LineSpan)
{
	/// <summary>Captures <paramref name="location"/>, or returns null when it is not in source.</summary>
	public static LocationInfo? From(Location? location) =>
		location is { SourceTree: { } tree }
			? new LocationInfo(tree.FilePath, location.SourceSpan, location.GetLineSpan().Span)
			: null;

	/// <summary>Rebuilds the location, for reporting.</summary>
	public Location ToLocation() => Location.Create(FilePath, TextSpan, LineSpan);
}
