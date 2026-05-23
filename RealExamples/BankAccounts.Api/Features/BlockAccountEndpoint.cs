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
using BankAccounts.Domain.Features.BlockAccount;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.Results;

namespace BankAccounts.Api.Features;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Maintainability", "CA1515:Consider making public types internal", Justification = "<Pending>")]
public sealed class BlockAccountEndpoint : MinimalEndpointRoute
{
	public override void AddRoutes(MinimalRouteBuilder app)
	{
		ArgumentNullException.ThrowIfNull(app);

		app.MapPost("/bank-accounts/{accountId:guid:required}/block",
			async (
				[FromRoute] Guid accountId,
				[FromBody, Required] string reason,
				IMediator mediator) =>
			await mediator.SendAsync(new BlockAccountCommand
			{
				AccountId = accountId,
				Reason = reason
			})
			.ConfigureAwait(false))
			.AllowAnonymous()
			.WithXResultSupport()
			.WithTags("BankAccounts")
			.WithName("BlockBankAccount")
			.WithSummary("Block bank account.")
			.WithDescription("Blocks the specify bank account.")
			.Produces200OK()
			.Produces400BadRequest()
			.Produces401Unauthorized()
			.Produces500InternalServerError();
	}
}
