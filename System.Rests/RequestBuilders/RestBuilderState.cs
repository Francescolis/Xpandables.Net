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

namespace System.Rests;

internal sealed class RestBuilderState
{
    internal RestSettings.Method? Method { get; set; }
    internal string? Path { get; set; }
    internal Func<IServiceProvider, string>? PathFactory { get; set; }
    internal AuthenticationHeaderValue? AuthenticationHeader { get; set; }
    internal Func<IServiceProvider, AuthenticationHeaderValue>? AuthenticationFactory { get; set; }
    internal ElementCollection? Headers { get; set; }
    internal string? HeaderModelName { get; set; }
    internal Func<IServiceProvider, ElementCollection>? HeadersFactory { get; set; }
    internal Dictionary<string, string>? PathParameters { get; set; }
    internal Dictionary<string, string?>? QueryParameters { get; set; }
    internal IDictionary<string, object?>? Cookies { get; set; }
    internal object? Body { get; set; }
    internal RestSettings.BodyFormat BodyFormat { get; set; } = RestSettings.BodyFormat.String;
    internal RestSettings.DataFormat DataFormat { get; set; } = RestSettings.DataFormat.Json;
    internal string ContentType { get; set; } = RestSettings.ContentType.Json;
    internal string Accept { get; set; } = RestSettings.ContentType.Json;
    internal bool IsSecured { get; set; }
    internal string Scheme { get; set; } = "Bearer";
}
