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

namespace System.Linq;

public sealed partial class PagedOperatorGenerator
{
	private static readonly DiagnosticDescriptor _missingCounterpart = new(
		"XPG001",
		"Paged counterpart missing",
		"AsyncEnumerable.{0}{1} returns a sequence but has no paged overload and cannot be generated: {2}. Declare it by hand in System.AsyncPaged/System.Linq.",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor _ownerNotPartial = new(
		"XPG002",
		"Owning class must be partial",
		"'{1}' owns '{0}' but is not partial; mark it partial",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor _requiredTypeMissing = new(
		"XPG003",
		"Required type not found",
		"'{0}' was not found in the compilation; paged operators cannot be generated",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor _claimedTwice = new(
		"XPG004",
		"Operator claimed twice",
		"'{0}' is claimed by both '{1}' and '{2}'",
		"Usage",
		DiagnosticSeverity.Error,
		isEnabledByDefault: true);

	private static DiagnosticDescriptor Descriptor(string id) => id switch
	{
		"XPG001" => _missingCounterpart,
		"XPG002" => _ownerNotPartial,
		"XPG003" => _requiredTypeMissing,
		"XPG004" => _claimedTwice,
		_ => throw new ArgumentOutOfRangeException(nameof(id)),
	};
}
