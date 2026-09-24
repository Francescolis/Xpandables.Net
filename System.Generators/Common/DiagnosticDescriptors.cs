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
/// Every diagnostic the Xpandables generators report, in one place, as listed in the analyzer release files.
/// </summary>
/// <remarks>Prefixes follow the design catalogue: XDQ for Data query arguments; HNR is the handler generator's
/// until its replacement.</remarks>
internal static class DiagnosticDescriptors
{
	private const string Usage = "Usage";

	/// <summary>XDQ001: a [DataQueryArgs] type must be partial.</summary>
	public static readonly DiagnosticDescriptor DataQueryArgsNotPartial = new(
		"XDQ001",
		"Argument type must be partial",
		"'{0}' is marked [DataQueryArgs] but is not partial; the generator cannot add members to it",
		Usage,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	/// <summary>XDQ002: the shape of a [DataQueryArgs] type is not supported.</summary>
	public static readonly DiagnosticDescriptor DataQueryArgsUnsupportedShape = new(
		"XDQ002",
		"Argument type shape not supported",
		"'{0}' cannot be a [DataQueryArgs] type: {1}",
		Usage,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	/// <summary>XDQ003: an int property cannot carry a paging marker.</summary>
	public static readonly DiagnosticDescriptor DataQueryArgsIntPropertyNotMarkable = new(
		"XDQ003",
		"Int property cannot carry a paging marker",
		"'{0}.{1}' is an int property that is neither a constructor parameter nor settable; passed to Skip/Take/Top/Page it would read 0. Give it a set or init accessor, or a constructor parameter of the same name.",
		Usage,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	/// <summary>XDQ004: a [DataQueryArgs] type has more argument slots than a compiled query supports.</summary>
	public static readonly DiagnosticDescriptor DataQueryArgsTooManySlots = new(
		"XDQ004",
		"Too many argument slots",
		"'{0}' has {1} public properties; a compiled query supports at most {2} argument slots",
		Usage,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	/// <summary>HNR001: the handler generator found no handler types.</summary>
	public static readonly DiagnosticDescriptor HandlersNotFound = new(
		"HNR001",
		"No handler types found",
		"The HandlerSourceGenerator did not find any types implementing handler-related interfaces",
		Usage,
		DiagnosticSeverity.Hidden,
		isEnabledByDefault: true);
}
