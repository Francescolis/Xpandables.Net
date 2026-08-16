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
namespace System.Data;

/// <summary>
/// Identifies an integer component extracted from a date or time expression.
/// </summary>
/// <remarks>
/// Date truncation (<see cref="DateTime.Date"/>) is deliberately absent: it yields a date rather than an
/// integer, so it has its own translation hook.
/// </remarks>
public enum SqlDatePart
{
	/// <summary>The year component.</summary>
	Year,

	/// <summary>The month component, 1 through 12.</summary>
	Month,

	/// <summary>The day of the month, 1 through 31.</summary>
	Day,

	/// <summary>The hour component, 0 through 23.</summary>
	Hour,

	/// <summary>The minute component, 0 through 59.</summary>
	Minute,

	/// <summary>The whole-second component, 0 through 59.</summary>
	Second,

	/// <summary>The millisecond component, 0 through 999.</summary>
	Millisecond,

	/// <summary>The day of the year, 1 through 366.</summary>
	DayOfYear,

	/// <summary>The day of the week, 0 (Sunday) through 6 (Saturday), matching <see cref="System.DayOfWeek"/>.</summary>
	DayOfWeek,

	/// <summary>The calendar quarter, 1 through 4.</summary>
	Quarter
}

/// <summary>
/// Identifies the unit of a date or time offset added to a date expression.
/// </summary>
public enum SqlDateInterval
{
	/// <summary>Years.</summary>
	Year,

	/// <summary>Months.</summary>
	Month,

	/// <summary>Days.</summary>
	Day,

	/// <summary>Hours.</summary>
	Hour,

	/// <summary>Minutes.</summary>
	Minute,

	/// <summary>Seconds.</summary>
	Second,

	/// <summary>Milliseconds.</summary>
	Millisecond
}
