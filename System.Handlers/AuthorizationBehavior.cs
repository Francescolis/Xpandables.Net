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

using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Claims;

namespace System.Handlers;

/// <summary>
/// Marker interface for requests that require authorization before execution.
/// </summary>
public interface IAuthorizedRequest
{
    /// <summary>
    /// Gets the authorization policy name to evaluate.
    /// Return <see langword="null"/> for default (authenticated-user-only) checks.
    /// </summary>
    string? PolicyName => null;

    /// <summary>
    /// Gets the roles required to execute this request.
    /// Return an empty array when no specific roles are needed.
    /// </summary>
    IReadOnlyCollection<string> RequiredRoles => [];
}

/// <summary>
/// Provides the <see cref="ClaimsPrincipal"/> for the current pipeline execution.
/// </summary>
public interface IPipelinePrincipalAccessor
{
    /// <summary>
    /// Gets the claims principal for the current operation.
    /// </summary>
    ClaimsPrincipal? Principal { get; }
}

/// <summary>
/// Evaluates the authorization policy named by <see cref="IAuthorizedRequest.PolicyName"/>.
/// </summary>
/// <remarks>
/// <para>The authorization behaviors call it after the caller has been authenticated and their roles
/// checked. A request that names a policy is refused when no evaluator is registered: a policy that
/// nothing evaluates must not let the request through.</para>
/// <para>ASP.NET Core applications register the evaluator built on <c>IAuthorizationService</c> with
/// <c>AddXAuthorizationPolicyEvaluator()</c> from Xpandables.AspNetCore.Net.</para>
/// </remarks>
public interface IPipelinePolicyEvaluator
{
    /// <summary>
    /// Determines whether <paramref name="principal"/> satisfies the policy <paramref name="policyName"/>
    /// for <paramref name="request"/>.
    /// </summary>
    /// <param name="principal">The authenticated caller.</param>
    /// <param name="policyName">The policy the request names.</param>
    /// <param name="request">The request, passed as the resource being authorized.</param>
    /// <param name="cancellationToken">A token to observe while evaluating.</param>
    /// <returns><see langword="true"/> when the policy is satisfied; otherwise <see langword="false"/>.</returns>
    ValueTask<bool> AuthorizeAsync(
        ClaimsPrincipal principal,
        string policyName,
        object request,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// A pipeline behavior that enforces authorization before the void request handler executes.
/// </summary>
/// <remarks>The caller must be authenticated and hold one of <see cref="IAuthorizedRequest.RequiredRoles"/>,
/// if any. A request naming a <see cref="IAuthorizedRequest.PolicyName"/> must also satisfy that policy,
/// evaluated by <paramref name="policyEvaluator"/>; without an evaluator it is refused.</remarks>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IAuthorizedRequest"/>.</typeparam>
/// <param name="principalAccessor">Provides the current user's <see cref="ClaimsPrincipal"/>.</param>
/// <param name="policyEvaluator">Evaluates the policy a request names, if registered.</param>
public sealed class AuthorizationBehavior<TRequest>(
    IPipelinePrincipalAccessor principalAccessor,
    IPipelinePolicyEvaluator? policyEvaluator = null) :
    IPipelineBehavior<TRequest>
    where TRequest : class, IRequest, IAuthorizedRequest
{
    /// <inheritdoc/>
    public ValueTask HandleAsync(
        TRequest request,
        RequestHandler nextHandler,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(nextHandler);

        ClaimsPrincipal principal = PipelineAuthorization.Authenticate(principalAccessor, request);

        return request.PolicyName is { } policyName
            ? AuthorizeThenHandleAsync(principal, policyName, request, nextHandler, cancellationToken)
            : nextHandler();
    }

    private async ValueTask AuthorizeThenHandleAsync(
        ClaimsPrincipal principal,
        string policyName,
        TRequest request,
        RequestHandler nextHandler,
        CancellationToken cancellationToken)
    {
        await PipelineAuthorization
            .AuthorizePolicyAsync(policyEvaluator, principal, policyName, request, cancellationToken)
            .ConfigureAwait(false);

        await nextHandler().ConfigureAwait(false);
    }
}

/// <summary>
/// A pipeline behavior that enforces authorization before the request handler executes.
/// </summary>
/// <remarks>The caller must be authenticated and hold one of <see cref="IAuthorizedRequest.RequiredRoles"/>,
/// if any. A request naming a <see cref="IAuthorizedRequest.PolicyName"/> must also satisfy that policy,
/// evaluated by <paramref name="policyEvaluator"/>; without an evaluator it is refused.</remarks>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IAuthorizedRequest"/>.</typeparam>
/// <typeparam name="TResponse">The type of the response returned by the request handler.</typeparam>
/// <param name="principalAccessor">Provides the current user's <see cref="ClaimsPrincipal"/>.</param>
/// <param name="policyEvaluator">Evaluates the policy a request names, if registered.</param>
public sealed class AuthorizationBehavior<TRequest, TResponse>(
    IPipelinePrincipalAccessor principalAccessor,
    IPipelinePolicyEvaluator? policyEvaluator = null) :
    IPipelineBehavior<TRequest, TResponse>
    where TRequest : class, IRequest<TResponse>, IAuthorizedRequest
{
    /// <inheritdoc/>
    public ValueTask<TResponse> HandleAsync(
        TRequest request,
        RequestHandler<TResponse> nextHandler,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(nextHandler);

        ClaimsPrincipal principal = PipelineAuthorization.Authenticate(principalAccessor, request);

        return request.PolicyName is { } policyName
            ? AuthorizeThenHandleAsync(principal, policyName, request, nextHandler, cancellationToken)
            : nextHandler();
    }

    private async ValueTask<TResponse> AuthorizeThenHandleAsync(
        ClaimsPrincipal principal,
        string policyName,
        TRequest request,
        RequestHandler<TResponse> nextHandler,
        CancellationToken cancellationToken)
    {
        await PipelineAuthorization
            .AuthorizePolicyAsync(policyEvaluator, principal, policyName, request, cancellationToken)
            .ConfigureAwait(false);

        return await nextHandler().ConfigureAwait(false);
    }
}

/// <summary>
/// A pipeline behavior that enforces authorization before the stream request handler executes.
/// </summary>
/// <remarks>The caller must be authenticated and hold one of <see cref="IAuthorizedRequest.RequiredRoles"/>,
/// if any; these checks run at dispatch. A request naming a <see cref="IAuthorizedRequest.PolicyName"/> must
/// also satisfy that policy, evaluated by <paramref name="policyEvaluator"/> when the stream is first
/// enumerated and before the rest of the pipeline runs; without an evaluator it is refused.</remarks>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IAuthorizedRequest"/>.</typeparam>
/// <typeparam name="TResponse">The type of items produced by the stream.</typeparam>
/// <param name="principalAccessor">Provides the current user's <see cref="ClaimsPrincipal"/>.</param>
/// <param name="policyEvaluator">Evaluates the policy a request names, if registered.</param>
public sealed class StreamAuthorizationBehavior<TRequest, TResponse>(
    IPipelinePrincipalAccessor principalAccessor,
    IPipelinePolicyEvaluator? policyEvaluator = null) :
    IStreamPipelineBehavior<TRequest, TResponse>
    where TRequest : class, IStreamRequest<TResponse>, IAuthorizedRequest
{
    /// <inheritdoc/>
    public IAsyncEnumerable<TResponse> HandleAsync(
        TRequest request,
        StreamRequestHandler<TResponse> nextHandler,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(nextHandler);

        ClaimsPrincipal principal = PipelineAuthorization.Authenticate(principalAccessor, request);

        return request.PolicyName is { } policyName
            ? AuthorizeThenStreamAsync(principal, policyName, request, nextHandler, cancellationToken)
            : nextHandler();
    }

    private async IAsyncEnumerable<TResponse> AuthorizeThenStreamAsync(
        ClaimsPrincipal principal,
        string policyName,
        TRequest request,
        StreamRequestHandler<TResponse> nextHandler,
        CancellationToken dispatchToken,
        [EnumeratorCancellation] CancellationToken enumerationToken = default)
    {
        using (PipelineCancellation.Link(dispatchToken, enumerationToken, out CancellationToken token))
        {
            await PipelineAuthorization
                .AuthorizePolicyAsync(policyEvaluator, principal, policyName, request, token)
                .ConfigureAwait(false);
        }

        await foreach (TResponse item in nextHandler().WithCancellation(enumerationToken).ConfigureAwait(false))
        {
            yield return item;
        }
    }
}

/// <summary>
/// A pipeline behavior that enforces authorization before the paged stream request handler executes.
/// </summary>
/// <remarks>The caller must be authenticated and hold one of <see cref="IAuthorizedRequest.RequiredRoles"/>,
/// if any; these checks run at dispatch. A request naming a <see cref="IAuthorizedRequest.PolicyName"/> must
/// also satisfy that policy, evaluated by <paramref name="policyEvaluator"/> when the sequence or its
/// pagination is first requested and before the rest of the pipeline runs; without an evaluator it is
/// refused.</remarks>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IAuthorizedRequest"/>.</typeparam>
/// <typeparam name="TResponse">The type of items produced by the paged stream.</typeparam>
/// <param name="principalAccessor">Provides the current user's <see cref="ClaimsPrincipal"/>.</param>
/// <param name="policyEvaluator">Evaluates the policy a request names, if registered.</param>
public sealed class PagedAuthorizationBehavior<TRequest, TResponse>(
    IPipelinePrincipalAccessor principalAccessor,
    IPipelinePolicyEvaluator? policyEvaluator = null) :
    IStreamPagedPipelineBehavior<TRequest, TResponse>
    where TRequest : class, IStreamPagedRequest<TResponse>, IAuthorizedRequest
{
    /// <inheritdoc/>
    public IAsyncPagedEnumerable<TResponse> HandleAsync(
        TRequest request,
        StreamPagedRequestHandler<TResponse> nextHandler,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(nextHandler);

        ClaimsPrincipal principal = PipelineAuthorization.Authenticate(principalAccessor, request);

        if (request.PolicyName is not { } policyName)
        {
            return nextHandler();
        }

        IPipelinePolicyEvaluator? evaluator = policyEvaluator;

        return AsyncPagedEnumerable.Create(async ct =>
        {
            using (PipelineCancellation.Link(cancellationToken, ct, out CancellationToken token))
            {
                await PipelineAuthorization
                    .AuthorizePolicyAsync(evaluator, principal, policyName, request, token)
                    .ConfigureAwait(false);
            }

            return nextHandler();
        });
    }
}

/// <summary>
/// Authorization checks shared by the authorization behaviors.
/// </summary>
internal static class PipelineAuthorization
{
    /// <summary>
    /// Returns the current principal once it is known to be authenticated and to hold one of the roles
    /// the request requires.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">The caller is not authenticated.</exception>
    /// <exception cref="ForbiddenAccessException">The caller lacks every required role.</exception>
    internal static ClaimsPrincipal Authenticate(IPipelinePrincipalAccessor principalAccessor, IAuthorizedRequest request)
    {
        ClaimsPrincipal? principal = principalAccessor.Principal;

        if (principal?.Identity is not { IsAuthenticated: true })
        {
            throw new UnauthorizedAccessException(
                "The current user is not authenticated and cannot execute this request.");
        }

        string[] requiredRoles = [.. request.RequiredRoles];

        if (requiredRoles is { Length: > 0 }
            && !Array.Exists(requiredRoles, principal.IsInRole))
        {
            throw new ForbiddenAccessException(
                "The current user does not have the required role to execute this request.");
        }

        return principal;
    }

    /// <summary>
    /// Ensures <paramref name="principal"/> satisfies <paramref name="policyName"/>.
    /// </summary>
    /// <exception cref="ForbiddenAccessException">The policy is not satisfied, or no evaluator is
    /// registered to evaluate it.</exception>
    internal static async ValueTask AuthorizePolicyAsync(
        IPipelinePolicyEvaluator? evaluator,
        ClaimsPrincipal principal,
        string policyName,
        object request,
        CancellationToken cancellationToken)
    {
        if (evaluator is null)
        {
            throw new ForbiddenAccessException(
                $"The request '{request.GetType().Name}' requires the policy '{policyName}', but no " +
                $"{nameof(IPipelinePolicyEvaluator)} is registered to evaluate it; the request is refused.");
        }

        if (!await evaluator.AuthorizeAsync(principal, policyName, request, cancellationToken).ConfigureAwait(false))
        {
            throw new ForbiddenAccessException(
                $"The current user does not satisfy the policy '{policyName}' required to execute this request.");
        }
    }
}
