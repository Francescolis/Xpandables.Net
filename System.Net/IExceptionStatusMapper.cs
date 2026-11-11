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
using System.Net;

namespace System;

/// <summary>
/// Maps an exception to the HTTP status code it answers with, before the built-in mapping of
/// <see cref="ExceptionExtensions.GetHttpStatusCode(Exception)"/>.
/// </summary>
/// <remarks>Register one implementation (<c>services.AddSingleton&lt;IExceptionStatusMapper, MyMapper&gt;()</c>):
/// Xpandables.AspNetCore.Net's result middleware and problem details service consult it first, for every exception they
/// answer. An exception the application does not map returns <see langword="false"/>, and the built-in mapping
/// applies.</remarks>
public interface IExceptionStatusMapper
{
	/// <summary>Gets the status code <paramref name="exception"/> answers with.</summary>
	/// <param name="exception">The exception to map.</param>
	/// <param name="statusCode">The status code, when the exception is mapped.</param>
	/// <returns><see langword="true"/> when the exception is mapped; otherwise <see langword="false"/>.</returns>
	bool TryGetStatusCode(Exception exception, out HttpStatusCode statusCode);
}
