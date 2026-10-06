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
#pragma warning disable IDE0130 // Namespace does not match folder structure
using System.Data;

namespace System.Handlers;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Pipeline behavior that wraps request handling in a data unit of work transaction.
/// </summary>
/// <remarks>
/// <para>The request is executed within a transaction that is committed on success. A failed <see cref="System.Results.Result"/> or an exception leaves it uncommitted, and its disposal rolls
/// it back, so a handler that writes, then reports a failure, has none of its writes committed. A commit that throws is
/// not followed by a rollback that could replace its exception.</para>
/// <para>Inside a transaction that is already active, System.Data joins it: this rollback then vetoes the outer
/// commit.</para>
/// </remarks>
/// <typeparam name="TRequest">The request type that requires a data unit of work.</typeparam>
/// <typeparam name="TResponse">The response type returned by the request.</typeparam>
/// <param name="unitOfWork">The data unit of work for transaction management: a request that requires one never runs
/// without it, so resolving this behavior fails when none is registered.</param>
/// <exception cref="ArgumentNullException"><paramref name="unitOfWork"/> is <see langword="null"/>.</exception>
public sealed class DataUnitOfWorkBehavior<TRequest, TResponse>(IDataUnitOfWork unitOfWork) : IPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>, IRequiresDataUnitOfWork
{
	private readonly IDataUnitOfWork _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));

	/// <inheritdoc/>
	public async ValueTask<TResponse> HandleAsync(
		TRequest context,
		RequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(nextHandler);
		ArgumentNullException.ThrowIfNull(context);

		IDataTransaction transaction = await _unitOfWork
			.BeginTransactionAsync(cancellationToken: cancellationToken)
			.ConfigureAwait(false);

		await using (transaction.ConfigureAwait(false))
		{
			TResponse response = await nextHandler().ConfigureAwait(false);

			if (response is System.Results.Result { IsSuccess: false })
			{
				return response;
			}

			await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
			return response;
		}
	}
}

/// <summary>
/// Pipeline behavior that wraps the handling of a request without a response in a data unit of work transaction:
/// committed when the handler completes, left uncommitted (rolled back by its disposal) when it throws.
/// </summary>
/// <typeparam name="TRequest">The request type that requires a data unit of work.</typeparam>
/// <param name="unitOfWork">The data unit of work for transaction management: a request that requires one never runs
/// without it, so resolving this behavior fails when none is registered.</param>
/// <exception cref="ArgumentNullException"><paramref name="unitOfWork"/> is <see langword="null"/>.</exception>
public sealed class DataUnitOfWorkBehavior<TRequest>(IDataUnitOfWork unitOfWork) : IPipelineBehavior<TRequest>
	where TRequest : class, IRequest, IRequiresDataUnitOfWork
{
	private readonly IDataUnitOfWork _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));

	/// <inheritdoc/>
	public async ValueTask HandleAsync(
		TRequest request,
		RequestHandler nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		IDataTransaction transaction = await _unitOfWork
			.BeginTransactionAsync(cancellationToken: cancellationToken)
			.ConfigureAwait(false);

		await using (transaction.ConfigureAwait(false))
		{
			await nextHandler().ConfigureAwait(false);
			await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
		}
	}
}
