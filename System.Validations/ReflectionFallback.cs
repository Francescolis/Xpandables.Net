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

using System.Diagnostics.CodeAnalysis;

namespace System.ComponentModel.DataAnnotations;

/// <summary>
/// The feature switch <c>Xpandables.Validations.ReflectionFallback.IsSupported</c>: whether Xpandables.Validations may use reflection — attribute validation and validator discovery for types the validator generator does not cover.
/// </summary>
/// <remarks>
/// <para>The switch is read from <see cref="AppContext"/>, and the package's <c>build/Xpandables.Validations.props</c> sets it from
/// the <c>XpandablesValidationsReflectionFallback</c> MSBuild property. When the property is set, the trimmer substitutes the value and removes the code
/// guarded by <see cref="IsSupported"/>.</para>
/// <para>It is enabled by default, native AOT publishing included: the generators that replace the reflection paths
/// ship library by library, and each path moves behind this switch in the release that ships its generator. A
/// path whose generator has not shipped does not consult it.</para>
/// <para>The property is not a <see cref="FeatureGuardAttribute"/> for <see cref="RequiresUnreferencedCodeAttribute"/>
/// yet: a guard must be false whenever the guarded code is trimmed, and this switch stays enabled unless the
/// application turns it off. It becomes one in the release whose build props turn it off for trimmed applications.</para>
/// </remarks>
internal static class ReflectionFallback
{
	/// <summary>The name of the switch, as set in <see cref="AppContext"/> and by the package's build props.</summary>
	internal const string SwitchName = "Xpandables.Validations.ReflectionFallback.IsSupported";

	/// <summary>Gets a value indicating whether the reflection paths are available.</summary>
	[FeatureSwitchDefinition(SwitchName)]
	internal static bool IsSupported => !AppContext.TryGetSwitch(SwitchName, out bool enabled) || enabled;
}
