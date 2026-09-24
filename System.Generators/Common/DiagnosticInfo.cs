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

using Microsoft.CodeAnalysis;

namespace System.Generators;

/// <summary>
/// A diagnostic a cached model can hold, turned into a <see cref="Diagnostic"/> only when it is reported.
/// </summary>
/// <remarks>Diagnostics are reported from their own output step, apart from the generated source, so that a
/// change in a message's location does not force the source to be regenerated, and the reverse.</remarks>
internal sealed record DiagnosticInfo(DiagnosticDescriptor Descriptor, LocationInfo? Location, EquatableArray<string> MessageArgs)
{
	/// <summary>Creates a diagnostic record for <paramref name="descriptor"/> at <paramref name="location"/>.</summary>
	public static DiagnosticInfo Create(DiagnosticDescriptor descriptor, Location? location, params string[] messageArgs) =>
		new(descriptor, LocationInfo.From(location), new EquatableArray<string>(messageArgs));

	/// <summary>Creates the diagnostic to report.</summary>
	public Diagnostic ToDiagnostic() =>
		Diagnostic.Create(Descriptor, Location?.ToLocation(), [.. MessageArgs]);
}
