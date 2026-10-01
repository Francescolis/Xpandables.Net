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
using System.Security.Claims;

using Microsoft.AspNetCore.Http;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Handlers;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Provides the authorization behaviors with the user of the current HTTP request.
/// </summary>
/// <remarks>Register with <c>AddXHttpContextPrincipalAccessor()</c>. Outside an HTTP request — a background
/// service dispatching through the mediator — there is no current user, and requests that require
/// authorization are refused as unauthenticated.</remarks>
/// <param name="httpContextAccessor">The accessor of the current <see cref="HttpContext"/>.</param>
public sealed class HttpContextPrincipalAccessor(IHttpContextAccessor httpContextAccessor) : IPipelinePrincipalAccessor
{
	/// <inheritdoc/>
	public ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;
}
