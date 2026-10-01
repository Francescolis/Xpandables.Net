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

/// <summary>A source location that compares by value; <see cref="Location"/> does not survive incremental caching.</summary>
/// <remarks>The syntax tree is kept, compared by reference: an unchanged document keeps its tree from one compilation to
/// the next, so caching holds, and a diagnostic is reported in that tree — where a <c>#pragma warning disable</c> applies.
/// A location re-created from its path alone is outside every tree, and no pragma could suppress the warning.</remarks>
internal sealed record LocationInfo(string Path, TextSpan Span, LinePositionSpan Lines, SyntaxTree? Tree = null)
{
	public Location ToLocation() => Tree is not null ? Location.Create(Tree, Span) : Location.Create(Path, Span, Lines);

	public static LocationInfo? From(Location? location) =>
		location is { SourceTree: { } tree }
			? new LocationInfo(tree.FilePath, location.SourceSpan, location.GetLineSpan().Span, tree)
			: null;
}
