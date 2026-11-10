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
namespace System.Text.Json;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Limits of the reader of a paged JSON body.
/// </summary>
public sealed class PagedJsonReaderOptions
{
	/// <summary>Gets the default limits: a header of at most 1 MiB.</summary>
	public static PagedJsonReaderOptions Default { get; } = new();

	/// <summary>
	/// Gets the largest header, in bytes, the reader accepts: everything before the <c>items</c> array (the pagination and any
	/// other root property), or the whole body when it has no items. It is counted from the start of the body (a UTF-8 byte
	/// order mark excluded) to the start of the items array. A longer header is a <see cref="JsonException"/>, raised once
	/// that many bytes are read without the header ending. 1 MiB by default.
	/// </summary>
	/// <exception cref="ArgumentOutOfRangeException">The value is zero or negative.</exception>
	public int MaxHeaderBytes
	{
		get;
		init
		{
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
			field = value;
		}
	} = 1024 * 1024;
}
