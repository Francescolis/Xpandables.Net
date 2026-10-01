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
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace System.Handlers;
#pragma warning restore IDE0130 // Namespace does not match folder structure

/// <summary>
/// Pipeline behavior that validates requests before passing them to the next handler.
/// </summary>
/// <typeparam name="TRequest">The request type to validate.</typeparam>
/// <typeparam name="TResponse">The response type returned by the request handler.</typeparam>
/// <param name="validator">The composite validator used to validate requests.</param>
public sealed class ValidationBehavior<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TRequest, TResponse>(ICompositeValidator<TRequest> validator) : IPipelineBehavior<TRequest, TResponse>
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

		await ValidationGuard.ValidateAsync(validator, context, cancellationToken).ConfigureAwait(false);
		return await nextHandler().ConfigureAwait(false);
	}
}

/// <summary>
/// Pipeline behavior that validates requests without a response before passing them to the next handler.
/// </summary>
/// <typeparam name="TRequest">The request type to validate.</typeparam>
/// <param name="validator">The composite validator used to validate requests.</param>
public sealed class ValidationBehavior<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TRequest>(ICompositeValidator<TRequest> validator) : IPipelineBehavior<TRequest>
	where TRequest : class, IRequest, IRequiresValidation
{
	/// <inheritdoc/>
	public async ValueTask HandleAsync(
		TRequest request,
		RequestHandler nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		await ValidationGuard.ValidateAsync(validator, request, cancellationToken).ConfigureAwait(false);
		await nextHandler().ConfigureAwait(false);
	}
}

/// <summary>
/// Pipeline behavior that validates stream requests before the stream is produced (when it is first enumerated).
/// </summary>
/// <typeparam name="TRequest">The request type to validate.</typeparam>
/// <typeparam name="TResponse">The stream item type.</typeparam>
/// <param name="validator">The composite validator used to validate requests.</param>
public sealed class StreamValidationBehavior<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TRequest, TResponse>(ICompositeValidator<TRequest> validator) : IStreamPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IStreamRequest<TResponse>, IRequiresValidation
{
	/// <inheritdoc/>
	public IAsyncEnumerable<TResponse> HandleAsync(
		TRequest request,
		StreamRequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		return ValidateThenStreamAsync(request, nextHandler, cancellationToken);
	}

	private async IAsyncEnumerable<TResponse> ValidateThenStreamAsync(
		TRequest request,
		StreamRequestHandler<TResponse> nextHandler,
		[EnumeratorCancellation] CancellationToken cancellationToken)
	{
		await ValidationGuard.ValidateAsync(validator, request, cancellationToken).ConfigureAwait(false);

		await foreach (TResponse item in nextHandler().WithCancellation(cancellationToken).ConfigureAwait(false))
		{
			yield return item;
		}
	}
}

/// <summary>
/// Pipeline behavior that validates paged stream requests before the pages are produced (when they are first used).
/// </summary>
/// <typeparam name="TRequest">The request type to validate.</typeparam>
/// <typeparam name="TResponse">The item type.</typeparam>
/// <param name="validator">The composite validator used to validate requests.</param>
public sealed class PagedValidationBehavior<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TRequest, TResponse>(ICompositeValidator<TRequest> validator) : IStreamPagedPipelineBehavior<TRequest, TResponse>
	where TRequest : class, IStreamPagedRequest<TResponse>, IRequiresValidation
{
	/// <inheritdoc/>
	public IAsyncPagedEnumerable<TResponse> HandleAsync(
		TRequest request,
		StreamPagedRequestHandler<TResponse> nextHandler,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentNullException.ThrowIfNull(nextHandler);

		return AsyncPagedEnumerable.Create<TResponse>(
			async first =>
			{
				// Cancelling either the request or the first use cancels the validation; a failed validation is not
				// kept: the next use validates again.
				using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, first);
				await ValidationGuard.ValidateAsync(validator, request, linked.Token).ConfigureAwait(false);
				return nextHandler();
			},
			PaginationStrategy.None);
	}
}

/// <summary>The validation step shared by the validation behaviors.</summary>
internal static class ValidationGuard
{
	internal static async ValueTask ValidateAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.AllProperties)] TRequest>(
		ICompositeValidator<TRequest> validator,
		TRequest request,
		CancellationToken cancellationToken)
		where TRequest : class, IRequiresValidation
	{
		IReadOnlyCollection<ValidationResult> validationResults = await validator
			.ValidateAsync(request, cancellationToken)
			.ConfigureAwait(false);

		if (validationResults.Count > 0)
		{
			throw new MultipleValidationException(validationResults);
		}
	}
}
