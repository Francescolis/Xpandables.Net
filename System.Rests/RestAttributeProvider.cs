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
/// Retrieves the <see cref="RestAttribute"/> of a request through its <see cref="IRestAttributeBuilder"/>: the one the
/// RestRequestGenerator implements from the request's attribute, or one written by hand. Nothing is read by reflection.
/// </summary>
/// <remarks>Stateless: the services a builder resolves from are the caller's, passed with each call.</remarks>
public sealed class RestAttributeProvider : IRestAttributeProvider
{
    /// <inheritdoc/>
    public RestAttribute GetRestAttribute(IRestRequest request, IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(serviceProvider);

        return request is IRestAttributeBuilder builder
            ? builder.Build(serviceProvider)
            : throw new RestConfigurationException(
                $"The request '{request.GetType().Name}' does not implement {nameof(IRestAttributeBuilder)}: decorate it with a " +
                $"{nameof(RestAttribute)} and declare it partial, so that the RestRequestGenerator of Xpandables.Generators " +
                "implements it (XRR005 reports a request that is not partial), or implement it. A request declared in an " +
                "assembly compiled without the generator (F#, Visual Basic) implements it by hand.");
    }
}
