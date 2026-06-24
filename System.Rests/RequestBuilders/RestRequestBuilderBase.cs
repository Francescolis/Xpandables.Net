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
namespace System.Rests;

/// <summary>
/// Provides a base class for REST request builders, offering common state management and validation for
/// constructing HTTP requests through a fluent API.
/// </summary>
/// <remarks>This abstract class is the foundation for all concrete builder types returned by
/// <see cref="RestRequestBuilder"/>. It holds the mutable configuration state accumulated via chained extension
/// methods and validates that required fields (HTTP method and URL) are set before building.</remarks>
public abstract class RestRequestBuilderBase
{
    internal RestBuilderState State { get; } = new();

    internal RestRequestBuilderBase() { }

    internal void Validate()
    {
        if (State.Method is null)
        {
            throw new InvalidOperationException(
                "HTTP method must be specified. Call one of: Get, Post, Put, Delete, Patch, Head, Options, Trace, Connect.");
        }

        if (State.Path is null && State.PathFactory is null)
        {
            throw new InvalidOperationException("Request URL must be specified.");
        }
    }
}
