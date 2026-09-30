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
/// Defines a builder for creating <see cref="RestAttribute"/> at runtime.
/// </summary>
/// <remarks>The RestRequestGenerator of Xpandables.Generators implements it, in a generated partial declaration of the
/// request, from the request's <see cref="RestAttribute"/>. Implement it yourself to build the attribute at run time: a
/// hand-written <see cref="Build(IServiceProvider)"/> is never replaced.</remarks>
public interface IRestAttributeBuilder : IRestRequest
{
    /// <summary>
    /// Creates a RestAttribute instance using the provided service provider.
    /// </summary>
    /// <param name="serviceProvider">An object that provides access to application services.</param>
    /// <returns>An instance of RestAttribute configured with the specified services.</returns>
    RestAttribute Build(IServiceProvider serviceProvider);
}
