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
namespace System.Collections.Generic;

/// <summary>
/// How a page of an <see cref="IQueryable{T}"/> reports its pagination: whether its total is counted, and how its
/// continuation token is signed.
/// </summary>
public sealed class PaginationOptions
{
	/// <summary>Gets the default options: the total is counted, the token is not signed.</summary>
	public static PaginationOptions Default { get; } = new();

	/// <summary>Gets a value indicating whether the total is left unknown: no count runs, <see cref="Pagination.TotalCount"/>
	/// is <see langword="null"/>. Required for a query of a provider that is not in memory when no asynchronous count is given.</summary>
	/// <remarks>An offset page with a positive <c>Take</c> is then read once as <c>Skip(skip).Take(take + 1)</c>: the extra
	/// row is not yielded, and the continuation token, the offset of the next page, is written only when it exists.</remarks>
	public bool SkipTotal { get; init; }

	/// <summary>Gets the protector that signs the continuation token of the page; <see langword="null"/> writes it unsigned.</summary>
	public ICursorTokenProtector? Protector { get; init; }
}
