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
using System.ComponentModel.DataAnnotations;
using System.Events.Aggregates;
using System.Requests;
using System.Results;

namespace BankAccounts.Domain.Features.BlockAccount;

public sealed class BlockAccountCommandHandler(IAggregateStore<Account> aggregateStore) : IRequestHandler<BlockAccountCommand>
{
	public async Task<Result> HandleAsync(BlockAccountCommand request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		try
		{
			Account account = await aggregateStore
				.LoadAsync(request.AccountId, cancellationToken)
				.ConfigureAwait(false);

			if (account == null)
			{
				return Result.NotFound("AccountId", $"Account {request.AccountId} not found");
			}

			account.CurrentState.Block(request.Reason);

			await aggregateStore
				.SaveAsync(account, cancellationToken)
				.ConfigureAwait(false);

			return Result.Success();
		}
		catch (UnauthorizedAccessException ex)
		{
			return Result.Conflict("AccountState", $"Cannot perform operation on account in current state: {ex.Message}");
		}
		catch (ValidationException ex)
		{
			var result = Result.Failure();
			if (ex.ValidationResult?.MemberNames != null && ex.ValidationResult.MemberNames.Any())
			{
				foreach (var member in ex.ValidationResult.MemberNames)
				{
					result = result.WithError(member, ex.ValidationResult.ErrorMessage ?? "Validation failed");
				}
			}
			else
			{
				result = result.WithError("Validation", ex.Message);
			}
			return result;
		}
	}
}
