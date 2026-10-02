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
namespace System.Events.Data;

/// <summary>
/// The stores write UTC times. A provider reads them back without a kind (SQL Server <c>datetime2</c>, SQLite, MySQL):
/// they are UTC, never the host's local time, as System.Data reads a <see cref="DateTimeOffset"/>.
/// </summary>
internal static class StoredTime
{
	internal static DateTime AsUtc(DateTime stored) =>
		stored.Kind == DateTimeKind.Local ? stored.ToUniversalTime() : DateTime.SpecifyKind(stored, DateTimeKind.Utc);

	internal static DateTime? AsUtc(DateTime? stored) => stored is { } value ? AsUtc(value) : null;

	internal static DateTimeOffset ToOffset(DateTime stored) => new(AsUtc(stored));
}
