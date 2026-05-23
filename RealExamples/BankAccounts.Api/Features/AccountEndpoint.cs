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
using BankAccounts.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel;
using System.Entities;
using System.Requests;
using System.Results;

namespace BankAccounts.Api.Features;

public sealed record AccountQuery : IRequestStreamPaged<AccountResult>
{
	[FromQuery]
	public Guid? AccountId { get; init; }
	[FromQuery, DefaultValue(10)]
	public int Count { get; init; } = 10;
}

public readonly record struct AccountResult
{
	public readonly required string AccountId { get; init; }
	public readonly required string AccountNumber { get; init; }
}

[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "<Pending>")]
public sealed class AccountEndpoint : MinimalEndpointRoute
{
	public override void AddRoutes(MinimalRouteBuilder app)
	{
		ArgumentNullException.ThrowIfNull(app);

		app.MapGet("/bank-accounts",
			async ([AsParameters] AccountQuery query, IMediator mediator) =>
				await mediator.SendAsync(query).ConfigureAwait(false))
				.AllowAnonymous()
				.WithXAsyncPagedSupport<AccountResult>()
				.WithXResultSupport()
				.WithTags("BankAccounts")
				.WithName("GetBankAccount")
				.WithSummary("Gets a bank account or accounts.")
				.WithDescription("Retrieves the specified bank account or accounts.")
				.Produces200OK<IAsyncPagedEnumerable<AccountResult>>()
				.Produces400BadRequest()
				.Produces401Unauthorized()
				.Produces500InternalServerError();
	}
}

public sealed class AccountQueryHandler(AccountDataContext context) : IRequestStreamPagedHandler<AccountQuery, AccountResult>
{
	public async Task<IExecutionResult<IAsyncPagedEnumerable<AccountResult>>> HandleAsync(
		AccountQuery request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		await Task.Yield();

		IAsyncPagedEnumerable<AccountResult> accounts = context.Accounts
			.Where(a => a.Status == EntityStatus.ACTIVE.Value && (request.AccountId == null || a.KeyId == request.AccountId))
			.Take(request.Count)
			.Select(a => new AccountResult
			{
				AccountId = a.KeyId.ToString(),
				AccountNumber = a.AccountNumber
			})
			.ToAsyncPagedEnumerable();

		return ExecutionResult.Success(accounts);
	}
}
