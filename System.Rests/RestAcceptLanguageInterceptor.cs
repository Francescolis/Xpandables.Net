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
using System.Globalization;
using System.Net.Http.Headers;

namespace System.Rests;

/// <summary>
/// Sends the caller's UI culture (<see cref="CultureInfo.CurrentUICulture"/>) as the <c>Accept-Language</c>
/// header of every request that does not set one.
/// </summary>
/// <remarks>Opt in with <c>AddXRestAcceptLanguage()</c>. The header is no longer added by default: the
/// culture of the calling thread is rarely what a service-to-service call should negotiate, and
/// <see cref="CultureInfo.CurrentCulture"/> (formatting) was used where the UI language was meant.</remarks>
public sealed class RestAcceptLanguageInterceptor : IRestRequestInterceptor
{
	/// <inheritdoc/>
	public ValueTask InterceptAsync(RestRequestContext context, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(context);

		string cultureName = CultureInfo.CurrentUICulture.Name;
		if (context.Message.Headers.AcceptLanguage.Count == 0 && !string.IsNullOrWhiteSpace(cultureName))
		{
			context.Message.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue(cultureName));
		}

		return ValueTask.CompletedTask;
	}
}
