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
namespace Microsoft.AspNetCore.Http;

/// <summary>
/// How <see cref="AsyncPagedResult{TResult}"/> links the next page: the query-string parameter that carries the
/// continuation token in <c>Link: &lt;…&gt;; rel="next"</c>.
/// </summary>
/// <remarks>Configure it with <c>services.Configure&lt;AsyncPagedLinkOptions&gt;(…)</c>; without a registration the
/// default name applies.</remarks>
public sealed class AsyncPagedLinkOptions
{
	/// <summary>The default name of the parameter: <c>continuationToken</c>.</summary>
	public const string DefaultContinuationTokenParameter = System.Text.Json.PagedJsonLines.ContinuationTokenParameter;

	/// <summary>Gets or sets the name of the query-string parameter of the token (matched case-insensitively when replaced).</summary>
	public string ContinuationTokenParameter { get; set; } = DefaultContinuationTokenParameter;
}
