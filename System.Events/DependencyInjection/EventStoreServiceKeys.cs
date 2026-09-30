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
namespace System.Events;

/// <summary>
/// Service keys of Xpandables.Events.
/// </summary>
public static class EventStoreServiceKeys
{
	/// <summary>
	/// The key of the keyed scoped <see cref="System.Data.IDataUnitOfWork"/> the event, outbox and inbox stores and
	/// <c>AggregateStore</c> share, so that one transaction covers an aggregate's events, snapshot and outbox rows.
	/// Registered by <c>AddXEventUnitOfWork</c>.
	/// </summary>
	public const string UnitOfWork = "Xpandables.Events.UnitOfWork";
}
