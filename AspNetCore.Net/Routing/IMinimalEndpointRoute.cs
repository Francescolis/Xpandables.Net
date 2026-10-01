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
namespace Microsoft.AspNetCore.Routing;

/// <summary>
/// Defines a contract for adding a group of minimal API routes to a web application.
/// </summary>
/// <remarks>Implementations are registered by the generated <c>AddXMinimalEndpointRoutesGenerated()</c>
/// (Xpandables.Generators) as transient services built by the container, so constructor injection works, and mapped by
/// <c>UseXMinimalEndpointRoutes()</c>. A route that needs its own services or middleware also implements
/// <c>System.Composition.IAddService</c> / <c>Microsoft.AspNetCore.Builder.IUseService</c>, run by the generated
/// <c>AddXServicesGenerated</c> / <c>UseXServicesGenerated</c>.</remarks>
public interface IMinimalEndpointRoute
{
	/// <summary>
	/// Configures and adds application-specific routes to the provided endpoint route builder.
	/// </summary>
	/// <remarks>
	/// <para>The <c>Map*</c> calls live in the implementing type, in the consuming assembly, so ASP.NET Core's
	/// Request Delegate Generator analyses them there. It works from the syntax at each call site and does not
	/// care that the call happens inside an interface implementation rather than in <c>Program.cs</c> — so this
	/// pattern is compatible with a trimmed or ahead-of-time published application.</para>
	/// <para>What the generator does require is that each handler be statically resolvable: pass a lambda or a
	/// method group directly to <c>Map*</c>. Passing a delegate held in a variable or returned from a factory
	/// produces <c>RDG002</c> in the consuming project and silently falls back to the reflection-based
	/// <c>RequestDelegateFactory</c>, which does not survive ahead-of-time compilation.</para>
	/// </remarks>
	/// <param name="app">The <see cref="IEndpointRouteBuilder"/> used to define and build the application's routing endpoints. Cannot be
	/// null.</param>
	void AddRoutes(IEndpointRouteBuilder app);
}
