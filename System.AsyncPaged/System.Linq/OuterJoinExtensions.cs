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
/// Provides outer join operations for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
/// <remarks>
/// These mirror the <c>LeftJoin</c> and <c>RightJoin</c> operators of <see cref="AsyncEnumerable"/>.
/// As in the BCL, the unmatched side is passed to the result selector as <see langword="default"/>,
/// so a result selector must be prepared to receive a null (or default) element.
/// <para>
/// <b>Pagination Note:</b> the results report the source's page size and current page only, without a total count or a
/// continuation token: a left join yields one row per outer element and a right join is driven by the inner sequence.
/// </para>
/// </remarks>
[OwnsPagedOperators("LeftJoin", "RightJoin")]
public static partial class OuterJoinExtensions
{
}
