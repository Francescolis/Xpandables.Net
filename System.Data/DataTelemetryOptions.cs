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
********************************************************************************/namespace System.Data;

/// <summary>
/// Configures the traces and metrics Xpandables.Data emits for each command (ActivitySource and Meter
/// <c>Xpandables.Data</c>).
/// </summary>
public sealed class DataTelemetryOptions
{
	/// <summary>
	/// Gets or sets whether a command span records its SQL text (<c>db.query.text</c>). Off by default: the text can
	/// carry data. Parameter values are never recorded.
	/// </summary>
	public bool RecordCommandText { get; set; }
}
