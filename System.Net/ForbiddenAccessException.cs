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
namespace System;

/// <summary>
/// The exception that is thrown when an authenticated caller is not allowed to perform an operation: a
/// required role is missing, or an authorization policy is not satisfied.
/// </summary>
/// <remarks>
/// <para>It derives from <see cref="UnauthorizedAccessException"/>, so code that catches that exception keeps
/// catching refusals. It maps to <c>403 Forbidden</c>
/// (<see cref="ExceptionExtensions.GetHttpStatusCode(Exception)"/>), while an
/// <see cref="UnauthorizedAccessException"/> — the caller is not authenticated — maps to <c>401
/// Unauthorized</c>, which asks the client to authenticate.</para>
/// </remarks>
public class ForbiddenAccessException : UnauthorizedAccessException
{
	/// <summary>
	/// Initializes a new instance of the <see cref="ForbiddenAccessException"/> class.
	/// </summary>
	public ForbiddenAccessException()
		: base("The current user is not allowed to perform this operation.")
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="ForbiddenAccessException"/> class with the specified message.
	/// </summary>
	/// <param name="message">The message that describes the refusal.</param>
	public ForbiddenAccessException(string? message)
		: base(message)
	{
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="ForbiddenAccessException"/> class with the specified message
	/// and inner exception.
	/// </summary>
	/// <param name="message">The message that describes the refusal.</param>
	/// <param name="innerException">The exception that caused the refusal, if any.</param>
	public ForbiddenAccessException(string? message, Exception? innerException)
		: base(message, innerException)
	{
	}
}
