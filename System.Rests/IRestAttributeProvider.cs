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
/// Provides a method to retrieve a RestAttribute based on a given IRestRequest.
/// This allows for the customization of REST attributes.
/// </summary>
public interface IRestAttributeProvider
{
    /// <summary>
    /// Retrieves the RestAttribute associated with a specific REST request, built against the services of the caller.
    /// </summary>
    /// <param name="request">The REST request for which the attribute is being retrieved.</param>
    /// <param name="serviceProvider">The services of the caller — the scope that resolved the client — passed to
    /// <see cref="IRestAttributeBuilder.Build(IServiceProvider)"/>, so that a builder reading the current user or tenant
    /// sees the caller's scope rather than the root.</param>
    /// <returns>Returns the corresponding RestAttribute for the provided request.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the request or the service provider is null.</exception>
    /// <exception cref="RestConfigurationException">Thrown when the request does not implement IRestAttributeBuilder
    /// (generated from its RestAttribute, or written by hand).</exception>
    RestAttribute GetRestAttribute(IRestRequest request, IServiceProvider serviceProvider);
}
