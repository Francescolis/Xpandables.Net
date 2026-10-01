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

using Microsoft.AspNetCore.Authorization;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Handlers;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Evaluates <see cref="IAuthorizedRequest.PolicyName"/> with the application's ASP.NET Core authorization
/// policies, through <see cref="IAuthorizationService"/>.
/// </summary>
/// <remarks>The request is passed as the resource being authorized, so resource-based authorization
/// handlers receive it. Register with <c>AddXAuthorizationPolicyEvaluator()</c>; the policies themselves are
/// configured with <c>AddAuthorization</c> / <c>AddAuthorizationBuilder</c> as usual.</remarks>
/// <param name="authorizationService">The ASP.NET Core authorization service.</param>
public sealed class AuthorizationServicePolicyEvaluator(IAuthorizationService authorizationService) : IPipelinePolicyEvaluator
{
	/// <inheritdoc/>
	public async ValueTask<bool> EvaluateAsync(
		ClaimsPrincipal principal,
		string policyName,
		object request,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(principal);
		ArgumentException.ThrowIfNullOrWhiteSpace(policyName);
		ArgumentNullException.ThrowIfNull(request);
		cancellationToken.ThrowIfCancellationRequested();

		AuthorizationResult result = await authorizationService
			.AuthorizeAsync(principal, request, policyName)
			.ConfigureAwait(false);

		return result.Succeeded;
	}
}
