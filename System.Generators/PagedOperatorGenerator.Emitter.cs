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
	private static class Emitter
	{
		internal static void Emit(SourceProductionContext context, GenerationPlan plan)
		{
			foreach (DiagnosticSpec diagnostic in plan.Diagnostics.Items)
			{
				context.ReportDiagnostic(Diagnostic.Create(
					Descriptor(diagnostic.Id),
					diagnostic.Location?.ToLocation() ?? Location.None,
					[.. diagnostic.Arguments.Items]));
			}
		}
	}
}
