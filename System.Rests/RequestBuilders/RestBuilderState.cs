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
using System.Collections;
using System.Net.Http.Headers;
using System.Net.Mime;

namespace System.Rests.RequestBuilders;

/// <summary>The configuration a request builder accumulates. A value and its factory are one setting: setting either
/// clears the other, so the last call wins.</summary>
internal sealed class RestBuilderState
{
	internal RestSettings.Method? Method { get; set; }

	internal string? Path { get; set { field = value; if (value is not null) { PathFactory = null; } } }

	internal Func<IServiceProvider, string>? PathFactory { get; set { field = value; if (value is not null) { Path = null; } } }

	internal AuthenticationHeaderValue? AuthenticationHeader
	{ get; set { field = value; if (value is not null) { AuthenticationFactory = null; } } }

	internal Func<IServiceProvider, AuthenticationHeaderValue>? AuthenticationFactory
	{ get; set { field = value; if (value is not null) { AuthenticationHeader = null; } } }

	internal ElementCollection? Headers { get; set { field = value; if (value is not null) { HeadersFactory = null; } } }

	internal string? HeaderModelName { get; set; }

	internal Func<IServiceProvider, ElementCollection>? HeadersFactory
	{ get; set { field = value; if (value is not null) { Headers = null; } } }

	internal Dictionary<string, string>? PathParameters { get; set; }
	internal Dictionary<string, string?>? QueryParameters { get; set; }
	internal IDictionary<string, object?>? Cookies { get; set; }
	internal object? Body { get; set; }
	internal string ContentType { get; set; } = MediaTypeNames.Application.Json;
	internal string Accept { get; set; } = MediaTypeNames.Application.Json;
	internal bool IsSecured { get; set; }
	internal string Scheme { get; set; } = "Bearer";

	/// <summary>
	/// Returns an independent copy of the state, for a built request definition to own.
	/// </summary>
	/// <remarks>
	/// A definition is normally built once and kept (often in a <see langword="static readonly"/>
	/// field) while the builder may keep being configured. Handing it the builder's live state would
	/// let every later change to the builder — a header added, a parameter overwritten — alter
	/// requests already built, and shared dictionaries would be written while being read.
	/// </remarks>
	internal RestBuilderState Snapshot() => new()
	{
		Method = Method,
		Path = Path,
		PathFactory = PathFactory,
		AuthenticationHeader = AuthenticationHeader,
		AuthenticationFactory = AuthenticationFactory,
		Headers = Headers?.Copy(),
		HeaderModelName = HeaderModelName,
		HeadersFactory = HeadersFactory,
		PathParameters = PathParameters is null ? null : new Dictionary<string, string>(PathParameters, PathParameters.Comparer),
		QueryParameters = QueryParameters is null ? null : new Dictionary<string, string?>(QueryParameters, QueryParameters.Comparer),
		Cookies = Cookies is null ? null : new Dictionary<string, object?>(Cookies),
		Body = Body,
		ContentType = ContentType,
		Accept = Accept,
		IsSecured = IsSecured,
		Scheme = Scheme
	};
}
