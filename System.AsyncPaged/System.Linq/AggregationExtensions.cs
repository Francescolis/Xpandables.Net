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
/// Provides keyed aggregation, indexing and shuffling operations for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
/// <remarks>
/// <c>CountBy</c>, <c>AggregateBy</c>, <c>Index</c> and <c>Shuffle</c> are deferred operators in
/// <see cref="AsyncEnumerable"/> — they return a sequence rather than a scalar — so a paged
/// counterpart is needed to keep the result a paged sequence.
/// <para>
/// <b>Pagination Note:</b> <c>Index</c> keeps the source's pagination: its items are the source's, one for one, in order.
/// <c>CountBy</c>, <c>AggregateBy</c> and <c>Shuffle</c> report the source's page size and current page only, without a
/// total count or a continuation token.
/// </para>
/// </remarks>
[OwnsPagedOperators("AggregateBy", "CountBy", "Index", "Shuffle")]
public static partial class AggregationExtensions
{
}
