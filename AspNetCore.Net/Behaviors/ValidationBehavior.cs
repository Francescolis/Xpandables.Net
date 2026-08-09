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

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Handlers;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Pipeline behavior that validates requests before passing them to the next handler.
/// </summary>
/// <typeparam name="TRequest">The request type to validate.</typeparam>
/// <typeparam name="TResponse">The response type returned by the request handler.</typeparam>
/// <param name="validator">The composite validator used to validate requests.</param>
public sealed class ValidationBehavior<TRequest, TResponse>(ICompositeValidator<TRequest> validator) : IPipelineBehavior<TRequest, TResponse>
		where TRequest : class, IRequest<TResponse>, IRequiresValidation
{
	/// <inheritdoc/>
	public async ValueTask<TResponse> HandleAsync(
		TRequest context,
		RequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(context);
		ArgumentNullException.ThrowIfNull(nextHandler);

		IReadOnlyCollection<ValidationResult> validationResults = await validator
			.ValidateAsync(context, cancellationToken)
			.ConfigureAwait(false);

		if (validationResults.Count > 0)
		{
			throw new MultipleValidationException(validationResults);
		}

		return await nextHandler().ConfigureAwait(false);
	}
}
