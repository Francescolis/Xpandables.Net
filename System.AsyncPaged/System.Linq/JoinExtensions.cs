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
/// Provides join extension methods for <see cref="IAsyncPagedEnumerable{TSource}"/>.
/// </summary>
/// <remarks>
/// <b>Pagination Note:</b> <c>Join</c> reports the source's page size and current page only, without a total count or a
/// continuation token: an outer element yields as many rows as it has matches. <c>GroupJoin</c> yields one result per
/// outer element and keeps the source's pagination, total and continuation token included.
/// </remarks>
[OwnsPagedOperators("GroupJoin", "Join")]
public static partial class JoinExtensions
{
}
