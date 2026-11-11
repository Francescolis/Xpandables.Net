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
namespace System.Events.IntegrationEvents;

/// <summary>
/// The error the outbox and the inbox store for a failure: the exception's type and message, then the first 4 000
/// characters of its <see cref="Exception.ToString"/>.
/// </summary>
internal static class EventErrors
{
	/// <summary>The most characters of the exception's details kept after its type and message.</summary>
	public const int DetailLength = 4_000;

	/// <summary>Describes <paramref name="exception"/> for the stored error.</summary>
	/// <param name="exception">The failure.</param>
	/// <returns>Its type and message, a new line, then the first <see cref="DetailLength"/> characters of its details.</returns>
	public static string Describe(Exception exception)
	{
		ArgumentNullException.ThrowIfNull(exception);

		string detail = exception.ToString();
		return $"{exception.GetType().FullName}: {exception.Message}{Environment.NewLine}{(detail.Length > DetailLength ? detail[..DetailLength] : detail)}";
	}
}
