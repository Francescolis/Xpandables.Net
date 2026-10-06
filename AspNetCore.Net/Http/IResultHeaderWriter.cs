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
using System.Results;

namespace Microsoft.AspNetCore.Http;

/// <summary>
/// Defines a contract for writing the status and headers of a result to an HTTP response.
/// </summary>
/// <remarks>The result filters and the result middleware call it before the body is written: it writes the response
/// status, the content type, the location and the result's headers, never the body (a success's value, or a failure's
/// problem details). <see cref="ResultHeaderWriter"/> is the implementation used when none is registered.</remarks>
public interface IResultHeaderWriter
{
	/// <summary>
	/// Writes the status, content type, location and headers of <paramref name="result"/> to the response.
	/// </summary>
	/// <param name="context">The HTTP context representing the current request and response. Cannot be null.</param>
	/// <param name="result">The result whose status and headers are written. Cannot be null.</param>
	/// <returns>A task that represents the asynchronous write operation.</returns>
	Task WriteAsync(HttpContext context, Result result);
}
