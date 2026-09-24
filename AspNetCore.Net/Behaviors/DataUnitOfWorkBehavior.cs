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
/// <para>When a unit of work is provided, the request is executed within a transaction that is committed on
/// success, and rolled back on exception or when the handler returns a failed <see cref="System.Results.Result"/>:
/// a handler that wrote, then reported a failure, used to have its writes committed.</para>
/// <para>Inside a transaction that is already active — a request sent from the handler of another one — the
/// behavior joins it: the outer owner commits or rolls back. Beginning a second transaction threw.</para>
/// </remarks>
/// <typeparam name="TRequest">The request type that requires a data unit of work.</typeparam>
/// <typeparam name="TResponse">The response type returned by the request.</typeparam>
/// <param name="unitOfWork">The data unit of work for transaction management. If <see langword="null"/>, no transaction is used.</param>
public sealed class DataUnitOfWorkBehavior<TRequest, TResponse>(IDataUnitOfWork? unitOfWork = default) : IPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IRequest<TResponse>, IRequiresDataUnitOfWork
{
	/// <inheritdoc/>
	public async ValueTask<TResponse> HandleAsync(
		TRequest context,
		RequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(nextHandler);
		ArgumentNullException.ThrowIfNull(context);

		if (unitOfWork is null || unitOfWork.HasActiveTransaction)
		{
			return await nextHandler().ConfigureAwait(false);
		}

		IDataTransaction transaction = await unitOfWork
			.BeginTransactionAsync(cancellationToken: cancellationToken)
			.ConfigureAwait(false);

		await using (transaction.ConfigureAwait(false))
		{
			try
			{
				TResponse response = await nextHandler().ConfigureAwait(false);

				if (response is System.Results.Result { IsSuccess: false })
				{
					await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
					return response;
				}

				await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

				return response;
			}
			catch
			{
				// CancellationToken.None: a rollback is a compensating action and must still run when
				// the failure was the cancellation itself. Passing the caller's token made
				// RollbackAsync throw straight away, leaving the transaction to be undone only by
				// disposal — later, and without the failure being attributable to a rollback.
				await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
				throw;
			}
		}
	}
}
