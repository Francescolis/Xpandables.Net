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

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Linq;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides key-based set operations for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
/// <remarks>
/// These mirror the <c>ExceptBy</c>, <c>IntersectBy</c> and <c>UnionBy</c> operators of
/// <see cref="AsyncEnumerable"/>, including the cancellation-aware asynchronous key selector
/// overloads, so that a keyed set operation does not drop the sequence back to a plain
/// <see cref="IAsyncEnumerable{T}"/>.
/// <para>
/// <b>Pagination Note:</b> the source pagination metadata is preserved as-is; it may no longer match
/// the element count once elements have been removed. Use
/// <see cref="MaterializationExtensions.MaterializeAsync{TSource}(IAsyncPagedEnumerable{TSource}, CancellationToken)"/>
/// when an accurate post-filter count is required.
/// </para>
/// </remarks>
[OwnsPagedOperators("ExceptBy", "IntersectBy", "UnionBy")]
public static partial class SetByExtensions
{
}
