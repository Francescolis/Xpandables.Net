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

using System.Runtime.CompilerServices;
using System.Security.Authentication;
using System.Security.Claims;

namespace System.Handlers;

/// <summary>
/// Marker interface for requests that require authorization before execution.
/// </summary>
public interface IAuthorizedRequest
{
	/// <summary>
	/// Gets the authorization policy name to evaluate.
	/// Return <see langword="null"/> or an empty string to evaluate no policy: only authentication and
	/// <see cref="RequiredRoles"/> are checked.
	/// </summary>
	string? PolicyName => null;

	/// <summary>
	/// Gets the roles of which the user must hold at least one to execute this request.
	/// Return an empty collection when no specific roles are needed.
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
/// The authorization behaviors resolve this service optionally. A request that names a policy is denied when no
/// evaluator is registered (fail closed). An ASP.NET Core application typically bridges it to
/// <c>IAuthorizationService.AuthorizeAsync(principal, request, policyName)</c>.
/// </remarks>
public interface IPipelinePolicyEvaluator
{
	/// <summary>
	/// Evaluates <paramref name="policyName"/> for <paramref name="principal"/> and <paramref name="request"/>.
	/// </summary>
	/// <param name="principal">The authenticated principal, which holds one of the required roles when the request
	/// requires any.</param>
	/// <param name="policyName">The policy the request names; never null or empty.</param>
	/// <param name="request">The request being authorized, as resource.</param>
	/// <param name="cancellationToken">The request's cancellation token.</param>
	/// <returns><see langword="true"/> when the policy is satisfied; otherwise, <see langword="false"/>.</returns>
	ValueTask<bool> EvaluateAsync(ClaimsPrincipal principal, string policyName, object request, CancellationToken cancellationToken);
}

/// <summary>
/// The checks shared by the four authorization behaviors: authentication, then roles, then the policy.
/// </summary>
internal static class AuthorizationGuard
{
	/// <summary>
	/// Returns the current principal when it is authenticated and holds one of the request's required roles.
	/// </summary>
	/// <exception cref="AuthenticationException">No principal, or the principal is not authenticated (401).</exception>
	/// <exception cref="UnauthorizedAccessException">The principal holds none of the required roles (403).</exception>
	internal static ClaimsPrincipal Authenticate(IPipelinePrincipalAccessor principalAccessor, IAuthorizedRequest request)
	{
		ClaimsPrincipal? principal = principalAccessor.Principal;

		if (principal?.Identity is not { IsAuthenticated: true })
		{
			throw new AuthenticationException(
				"The current user is not authenticated and cannot execute this request.");
		}

		IReadOnlyCollection<string> requiredRoles = request.RequiredRoles;

		if (requiredRoles.Count > 0 && !IsInAnyRole(principal, requiredRoles))
		{
			throw new UnauthorizedAccessException(
				"The current user does not have the required role to execute this request.");
		}

		return principal;
	}

	/// <summary>
	/// Evaluates <paramref name="policyName"/> with <paramref name="policyEvaluator"/>.
	/// </summary>
	/// <exception cref="UnauthorizedAccessException">No evaluator is registered, or the policy is not satisfied (403).</exception>
	internal static async ValueTask EvaluatePolicyAsync(
		IPipelinePolicyEvaluator? policyEvaluator,
		ClaimsPrincipal principal,
		string policyName,
		object request,
		CancellationToken cancellationToken)
	{
		if (policyEvaluator is null)
		{
			throw new UnauthorizedAccessException(
				$"The request requires the policy '{policyName}', but no {nameof(IPipelinePolicyEvaluator)} is registered to evaluate it.");
		}

		if (!await policyEvaluator.EvaluateAsync(principal, policyName, request, cancellationToken).ConfigureAwait(false))
		{
			throw new UnauthorizedAccessException(
				$"The current user does not satisfy the policy '{policyName}' required to execute this request.");
		}
	}

	private static bool IsInAnyRole(ClaimsPrincipal principal, IReadOnlyCollection<string> roles)
	{
		// Indexing a list avoids the boxed enumerator of a foreach over the interface.
		if (roles is IList<string> list)
		{
			for (int i = 0; i < list.Count; i++)
			{
				if (principal.IsInRole(list[i]))
				{
					return true;
				}
			}

			return false;
		}

		foreach (string role in roles)
		{
			if (principal.IsInRole(role))
			{
				return true;
			}
		}

		return false;
	}
}

/// <summary>
/// A pipeline behavior that enforces authorization before the void request handler executes.
/// </summary>
/// <remarks>
/// An unauthenticated caller gets <see cref="AuthenticationException"/> (401); a caller missing every required role, or
/// failing the request's policy, gets <see cref="UnauthorizedAccessException"/> (403). A policy is evaluated by the
/// registered <see cref="IPipelinePolicyEvaluator"/>; without one, a request that names a policy is denied.
/// </remarks>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IAuthorizedRequest"/>.</typeparam>
public sealed class AuthorizationBehavior<TRequest> : IPipelineBehavior<TRequest>
	where TRequest : class, IRequest, IAuthorizedRequest
{
	private readonly IPipelinePrincipalAccessor _principalAccessor;
	private readonly IPipelinePolicyEvaluator? _policyEvaluator;

	/// <summary>Creates the behavior without a policy evaluator: a request that names a policy is denied.</summary>
	/// <param name="principalAccessor">Provides the current user's <see cref="ClaimsPrincipal"/>.</param>
	public AuthorizationBehavior(IPipelinePrincipalAccessor principalAccessor)
		: this(principalAccessor, null)
	{
	}

	/// <summary>Creates the behavior.</summary>
	/// <param name="principalAccessor">Provides the current user's <see cref="ClaimsPrincipal"/>.</param>
	/// <param name="policyEvaluator">Evaluates <see cref="IAuthorizedRequest.PolicyName"/>; optional.</param>
	public AuthorizationBehavior(IPipelinePrincipalAccessor principalAccessor, IPipelinePolicyEvaluator? policyEvaluator = null)
	{
		ArgumentNullException.ThrowIfNull(principalAccessor);
		_principalAccessor = principalAccessor;
		_policyEvaluator = policyEvaluator;
	}

	/// <inheritdoc/>
	public ValueTask HandleAsync(
		TRequest request,
		RequestHandler nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		ClaimsPrincipal principal = AuthorizationGuard.Authenticate(_principalAccessor, request);

		return request.PolicyName is { Length: > 0 } policyName
			? EvaluateThenHandleAsync(principal, policyName, request, nextHandler, cancellationToken)
			: nextHandler();
	}

	private async ValueTask EvaluateThenHandleAsync(
		ClaimsPrincipal principal,
		string policyName,
		TRequest request,
		RequestHandler nextHandler,
		CancellationToken cancellationToken)
	{
		await AuthorizationGuard.EvaluatePolicyAsync(_policyEvaluator, principal, policyName, request, cancellationToken).ConfigureAwait(false);
		await nextHandler().ConfigureAwait(false);
	}
}

/// <summary>
/// A pipeline behavior that enforces authorization before the request handler executes.
/// </summary>
/// <remarks>
/// An unauthenticated caller gets <see cref="AuthenticationException"/> (401); a caller missing every required role, or
/// failing the request's policy, gets <see cref="UnauthorizedAccessException"/> (403). A policy is evaluated by the
/// registered <see cref="IPipelinePolicyEvaluator"/>; without one, a request that names a policy is denied.
/// </remarks>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IAuthorizedRequest"/>.</typeparam>
/// <typeparam name="TResponse">The type of the response returned by the request handler.</typeparam>
public sealed class AuthorizationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>, IAuthorizedRequest
{
	private readonly IPipelinePrincipalAccessor _principalAccessor;
	private readonly IPipelinePolicyEvaluator? _policyEvaluator;

	/// <summary>Creates the behavior without a policy evaluator: a request that names a policy is denied.</summary>
	/// <param name="principalAccessor">Provides the current user's <see cref="ClaimsPrincipal"/>.</param>
	public AuthorizationBehavior(IPipelinePrincipalAccessor principalAccessor)
		: this(principalAccessor, null)
	{
	}

	/// <summary>Creates the behavior.</summary>
	/// <param name="principalAccessor">Provides the current user's <see cref="ClaimsPrincipal"/>.</param>
	/// <param name="policyEvaluator">Evaluates <see cref="IAuthorizedRequest.PolicyName"/>; optional.</param>
	public AuthorizationBehavior(IPipelinePrincipalAccessor principalAccessor, IPipelinePolicyEvaluator? policyEvaluator = null)
	{
		ArgumentNullException.ThrowIfNull(principalAccessor);
		_principalAccessor = principalAccessor;
		_policyEvaluator = policyEvaluator;
	}

	/// <inheritdoc/>
	public ValueTask<TResponse> HandleAsync(
		TRequest request,
		RequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		ClaimsPrincipal principal = AuthorizationGuard.Authenticate(_principalAccessor, request);

		return request.PolicyName is { Length: > 0 } policyName
			? EvaluateThenHandleAsync(principal, policyName, request, nextHandler, cancellationToken)
			: nextHandler();
	}

	private async ValueTask<TResponse> EvaluateThenHandleAsync(
		ClaimsPrincipal principal,
		string policyName,
		TRequest request,
		RequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken)
	{
		await AuthorizationGuard.EvaluatePolicyAsync(_policyEvaluator, principal, policyName, request, cancellationToken).ConfigureAwait(false);
		return await nextHandler().ConfigureAwait(false);
	}
}

/// <summary>
/// A pipeline behavior that enforces authorization before the stream request handler executes.
/// </summary>
/// <remarks>
/// Authentication and roles are checked at the call. A policy is evaluated asynchronously on the first
/// <c>MoveNextAsync</c> of each enumeration of the returned sequence, and the handler's stream is only requested once it
/// passed.
/// </remarks>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IAuthorizedRequest"/>.</typeparam>
/// <typeparam name="TResponse">The type of items produced by the stream.</typeparam>
public sealed class StreamAuthorizationBehavior<TRequest, TResponse> : IStreamPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IStreamRequest<TResponse>, IAuthorizedRequest
{
	private readonly IPipelinePrincipalAccessor _principalAccessor;
	private readonly IPipelinePolicyEvaluator? _policyEvaluator;

	/// <summary>Creates the behavior without a policy evaluator: a request that names a policy is denied.</summary>
	/// <param name="principalAccessor">Provides the current user's <see cref="ClaimsPrincipal"/>.</param>
	public StreamAuthorizationBehavior(IPipelinePrincipalAccessor principalAccessor)
		: this(principalAccessor, null)
	{
	}

	/// <summary>Creates the behavior.</summary>
	/// <param name="principalAccessor">Provides the current user's <see cref="ClaimsPrincipal"/>.</param>
	/// <param name="policyEvaluator">Evaluates <see cref="IAuthorizedRequest.PolicyName"/>; optional.</param>
	public StreamAuthorizationBehavior(IPipelinePrincipalAccessor principalAccessor, IPipelinePolicyEvaluator? policyEvaluator = null)
	{
		ArgumentNullException.ThrowIfNull(principalAccessor);
		_principalAccessor = principalAccessor;
		_policyEvaluator = policyEvaluator;
	}

	/// <inheritdoc/>
	public IAsyncEnumerable<TResponse> HandleAsync(
		TRequest request,
		StreamRequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		ClaimsPrincipal principal = AuthorizationGuard.Authenticate(_principalAccessor, request);

		return request.PolicyName is { Length: > 0 } policyName
			? EvaluateThenStreamAsync(principal, policyName, request, nextHandler, cancellationToken)
			: nextHandler();
	}

	private async IAsyncEnumerable<TResponse> EvaluateThenStreamAsync(
		ClaimsPrincipal principal,
		string policyName,
		TRequest request,
		StreamRequestHandler<TResponse> nextHandler,
		[EnumeratorCancellation] CancellationToken cancellationToken)
	{
		await AuthorizationGuard.EvaluatePolicyAsync(_policyEvaluator, principal, policyName, request, cancellationToken).ConfigureAwait(false);

		await foreach (TResponse item in nextHandler().WithCancellation(cancellationToken).ConfigureAwait(false))
		{
			yield return item;
		}
	}
}

/// <summary>
/// A pipeline behavior that enforces authorization before the paged stream request handler executes.
/// </summary>
/// <remarks>
/// Authentication and roles are checked at the call. A policy is evaluated asynchronously on the first
/// <c>MoveNextAsync</c> or <c>GetPaginationAsync</c> of the returned sequence, and the handler's sequence is only
/// requested once it passed. Once the check passes and the handler's sequence is obtained, the returned sequence
/// keeps it (its views and later enumerations share it); a denied, cancelled or failed attempt is evaluated again on
/// the next use of that sequence.
/// </remarks>
/// <typeparam name="TRequest">The type of the request. Must implement <see cref="IAuthorizedRequest"/>.</typeparam>
/// <typeparam name="TResponse">The type of items produced by the paged stream.</typeparam>
public sealed class PagedAuthorizationBehavior<TRequest, TResponse> : IStreamPagedPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IStreamPagedRequest<TResponse>, IAuthorizedRequest
{
	private readonly IPipelinePrincipalAccessor _principalAccessor;
	private readonly IPipelinePolicyEvaluator? _policyEvaluator;

	/// <summary>Creates the behavior without a policy evaluator: a request that names a policy is denied.</summary>
	/// <param name="principalAccessor">Provides the current user's <see cref="ClaimsPrincipal"/>.</param>
	public PagedAuthorizationBehavior(IPipelinePrincipalAccessor principalAccessor)
		: this(principalAccessor, null)
	{
	}

	/// <summary>Creates the behavior.</summary>
	/// <param name="principalAccessor">Provides the current user's <see cref="ClaimsPrincipal"/>.</param>
	/// <param name="policyEvaluator">Evaluates <see cref="IAuthorizedRequest.PolicyName"/>; optional.</param>
	public PagedAuthorizationBehavior(IPipelinePrincipalAccessor principalAccessor, IPipelinePolicyEvaluator? policyEvaluator = null)
	{
		ArgumentNullException.ThrowIfNull(principalAccessor);
		_principalAccessor = principalAccessor;
		_policyEvaluator = policyEvaluator;
	}

	/// <inheritdoc/>
	public IAsyncPagedEnumerable<TResponse> HandleAsync(
		TRequest request,
		StreamPagedRequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		ClaimsPrincipal principal = AuthorizationGuard.Authenticate(_principalAccessor, request);

		if (request.PolicyName is not { Length: > 0 } policyName)
		{
			return nextHandler();
		}

		return AsyncPagedEnumerable.Create<TResponse>(
			async first =>
			{
				// Cancelling either the request or the first use cancels the evaluation; a denied or cancelled check is
				// not kept: the next use evaluates again.
				using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, first);
				await AuthorizationGuard.EvaluatePolicyAsync(_policyEvaluator, principal, policyName, request, linked.Token).ConfigureAwait(false);
				return nextHandler();
			},
			PaginationStrategy.None);
	}
}
