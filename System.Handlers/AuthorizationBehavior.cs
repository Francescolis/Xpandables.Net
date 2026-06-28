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
/// A pipeline behavior that enforces authorization before the void request handler executes.
/// </summary>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IAuthorizedRequest"/>.</typeparam>
/// <param name="principalAccessor">Provides the current user's <see cref="ClaimsPrincipal"/>.</param>
public sealed class AuthorizationBehavior<TRequest>(
    IPipelinePrincipalAccessor principalAccessor) :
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
            throw new UnauthorizedAccessException(
                "The current user does not have the required role to execute this request.");
        }

        return nextHandler();
    }
}

/// <summary>
/// A pipeline behavior that enforces authorization before the request handler executes.
/// </summary>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IAuthorizedRequest"/>.</typeparam>
/// <typeparam name="TResponse">The type of the response returned by the request handler.</typeparam>
/// <param name="principalAccessor">Provides the current user's <see cref="ClaimsPrincipal"/>.</param>
public sealed class AuthorizationBehavior<TRequest, TResponse>(
    IPipelinePrincipalAccessor principalAccessor) :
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
            throw new UnauthorizedAccessException(
                "The current user does not have the required role to execute this request.");
        }

        return nextHandler();
    }
}

/// <summary>
/// A pipeline behavior that enforces authorization before the stream request handler executes.
/// </summary>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IAuthorizedRequest"/>.</typeparam>
/// <typeparam name="TResponse">The type of items produced by the stream.</typeparam>
/// <param name="principalAccessor">Provides the current user's <see cref="ClaimsPrincipal"/>.</param>
public sealed class StreamAuthorizationBehavior<TRequest, TResponse>(
    IPipelinePrincipalAccessor principalAccessor) :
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
            throw new UnauthorizedAccessException(
                "The current user does not have the required role to execute this request.");
        }

        return nextHandler();
    }
}

/// <summary>
/// A pipeline behavior that enforces authorization before the paged stream request handler executes.
/// </summary>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IAuthorizedRequest"/>.</typeparam>
/// <typeparam name="TResponse">The type of items produced by the paged stream.</typeparam>
/// <param name="principalAccessor">Provides the current user's <see cref="ClaimsPrincipal"/>.</param>
public sealed class PagedAuthorizationBehavior<TRequest, TResponse>(
    IPipelinePrincipalAccessor principalAccessor) :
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
            throw new UnauthorizedAccessException(
                "The current user does not have the required role to execute this request.");
        }

        return nextHandler();
    }
}
