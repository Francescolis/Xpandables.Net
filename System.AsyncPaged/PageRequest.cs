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
/// The page sizes a server accepts: a request above <see cref="MaxPageSize"/> is clamped to it, a request without a
/// size gets <see cref="DefaultPageSize"/>.
/// </summary>
/// <remarks>An options class: Xpandables.AspNetCore.AsyncPaged registers it as <c>IOptions&lt;PaginationLimits&gt;</c>.
/// <see cref="Pagination.FromRequest"/> refuses limits where either value is not positive or the default exceeds the
/// maximum.</remarks>
public sealed class PaginationLimits
{
	/// <summary>Gets or sets the largest page size. 1000 by default.</summary>
	public int MaxPageSize { get; set; } = 1000;

	/// <summary>Gets or sets the page size of a request that names none. 50 by default.</summary>
	public int DefaultPageSize { get; set; } = 50;
}

/// <summary>
/// A page a client asked for, validated: its size within the limits and its continuation token read.
/// </summary>
/// <param name="PageSize">The page size, between 1 and the maximum of the limits.</param>
/// <param name="Token">The continuation token the client sent, or <see langword="null"/> for the first page.</param>
public readonly record struct PageRequest(int PageSize, ContinuationToken? Token)
{
	/// <summary>Gets the offset of an offset page: 0 for the first page, else the offset of the token.</summary>
	/// <returns>The number of rows to skip.</returns>
	/// <exception cref="CursorTokenException">The token is a cursor token (it positions a keyset page), a
	/// <see langword="default"/> token (it has no position), or its offset is beyond what <c>Skip</c> accepts.</exception>
	[Diagnostics.CodeAnalysis.SuppressMessage(
		"Design",
		"CA1024:Use properties where appropriate",
		Justification = "Throws for a cursor token or an offset beyond Int32, which a property getter must not (CA1065).")]
	public int GetOffset() => Token switch
	{
		null => 0,
		{ Kind: ContinuationTokenKind.Offset, Offset: <= int.MaxValue } token => (int)token.Offset,
		{ Kind: ContinuationTokenKind.Offset } => throw new CursorTokenException("The offset of the continuation token is beyond the largest offset a page accepts."),
		{ Kind: ContinuationTokenKind.None } => throw new CursorTokenException("A default continuation token has no position: it is neither an offset nor a cursor."),
		_ => throw new CursorTokenException("A cursor continuation token positions a keyset page, not an offset page.")
	};
}

/// <summary>
/// The exception thrown when a client asks for a page size of zero or less. Xpandables.AspNetCore.AsyncPaged answers it
/// with 400.
/// </summary>
public sealed class PageSizeOutOfRangeException : ArgumentOutOfRangeException
{
	private const string ParameterName = "pageSize";

	/// <inheritdoc/>
	public override string? ParamName => ParameterName;

	/// <summary>Initializes a new instance with a default message.</summary>
	public PageSizeOutOfRangeException()
		: base(ParameterName, "The page size must be positive.")
	{
	}

	/// <summary>Initializes a new instance with a message.</summary>
	/// <param name="message">What is wrong with the page size.</param>
	public PageSizeOutOfRangeException(string message)
		: base(ParameterName, message)
	{
	}

	/// <summary>Initializes a new instance with a message and the exception that revealed the problem.</summary>
	/// <param name="message">What is wrong with the page size.</param>
	/// <param name="innerException">The exception that revealed it.</param>
	public PageSizeOutOfRangeException(string message, Exception innerException)
		: base(message, innerException)
	{
	}

	/// <summary>Initializes a new instance for the page size a client asked for.</summary>
	/// <param name="pageSize">The page size asked for.</param>
	public PageSizeOutOfRangeException(int pageSize)
		: base(ParameterName, pageSize, $"The page size must be positive; {pageSize} was requested.")
	{
	}
}
