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
using System.ComponentModel.DataAnnotations;

namespace System.Events.IntegrationEvents;

/// <summary>
/// Options of the inbox store.
/// </summary>
public sealed record InboxOptions
{
	/// <summary>
	/// Gets or sets the number of attempts after which a failing event is suspended for a consumer: its receives return
	/// <see cref="EventStatus.SUSPENDED"/> and it is not processed again. The default is 10.
	/// </summary>
	[Range(1, 1000)]
	public int MaxAttempts { get; set; } = 10;

	/// <summary>
	/// Gets or sets how long a receiver owns an event before another receiver may reclaim it, when the receive does not
	/// pass a visibility timeout. Set it above the longest time a consumer takes. The default is 5 minutes.
	/// </summary>
	public TimeSpan Lease { get; set; } = TimeSpan.FromMinutes(5);
}
