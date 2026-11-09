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
using Microsoft.Extensions.Options;

namespace System.Rests;

/// <summary>
/// Builds the <see cref="RestClientOptions"/> of a named client from the options every client shares: a copy of the
/// default-named options, then the configuration of its name. <c>services.Configure&lt;RestClientOptions&gt;(...)</c> thus
/// reaches every client, and <c>ConfigureXRestClientOptions(name, ...)</c> overrides it for one. A
/// <c>ConfigureAll</c> action runs for the shared options and again for the named ones: it is expected to assign values.
/// </summary>
/// <remarks>A named client's options take the shared ones when they are built. <see cref="IOptionsMonitor{TOptions}"/> rebuilds
/// a name only when that name's own sources change. A named client follows a run-time reload through a reloadable source of
/// its own name (<c>services.Configure&lt;RestClientOptions&gt;(name, configuration)</c>); without one, it keeps the shared
/// values it was built with. Resilience pipelines are built once per client.
/// A closed <see cref="IOptionsFactory{TOptions}"/> of <see cref="RestClientOptions"/> registered by the application wins,
/// whether registered before or after <c>AddXRest...</c> (<c>TryAdd</c>, then last registration).
/// An application's own <see cref="IOptionsFactory{TOptions}"/> replaces this one, and with it the start from the shared options.</remarks>
internal sealed class RestClientOptionsFactory(
	IEnumerable<IConfigureOptions<RestClientOptions>> setups,
	IEnumerable<IPostConfigureOptions<RestClientOptions>> postConfigures,
	IEnumerable<IValidateOptions<RestClientOptions>> validations)
	: OptionsFactory<RestClientOptions>(setups, postConfigures, validations)
{
	/// <inheritdoc/>
	protected override RestClientOptions CreateInstance(string name) =>
		name == Options.DefaultName
			? base.CreateInstance(name)
			: Create(Options.DefaultName).Copy();
}
