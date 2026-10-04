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

namespace System.Handlers;

/// <summary>
/// Wraps an <see cref="IAsyncEnumerable{T}"/> produced by a request pipeline so that the ambient request
/// scope established by <see cref="RequestScopeAccessor"/> is active for every step of the enumeration.
/// </summary>
/// <remarks>
/// The scope is re-established around each step rather than once for the enumeration: a step runs on the consumer's
/// execution context, which does not carry it. A step whose consumer already has the provider ambient is the source's
/// own call; any other enters the scope with one <see cref="AsyncLocal{T}"/> write inside an async method, whose
/// return restores the consumer's context.
/// </remarks>
/// <typeparam name="T">The item type.</typeparam>
/// <param name="provider">The request-scoped provider.</param>
/// <param name="source">The pipeline's sequence.</param>
/// <param name="creationToken">The token of the request, observed together with the enumeration's own token.</param>
internal sealed class ScopedAsyncEnumerable<T>(
	IServiceProvider provider,
	IAsyncEnumerable<T> source,
	CancellationToken creationToken) : IAsyncEnumerable<T>
{
	[Diagnostics.CodeAnalysis.SuppressMessage(
		"Reliability",
		"CA2000:Dispose objects before losing scope",
		Justification = "The linked source is handed to the enumerator, whose disposal disposes it.")]
	public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
	{
		CancellationTokenSource? linked = null;
		CancellationToken token = cancellationToken;
		if (creationToken.CanBeCanceled)
		{
			if (cancellationToken.CanBeCanceled && cancellationToken != creationToken)
			{
				linked = CancellationTokenSource.CreateLinkedTokenSource(creationToken, cancellationToken);
				token = linked.Token;
			}
			else
			{
				token = creationToken;
			}
		}

		IAsyncEnumerator<T> enumerator;
		using (PipelineServices.EnterScope(provider))
		{
			enumerator = source.GetAsyncEnumerator(token);
		}

		return new Enumerator(provider, enumerator, linked);
	}

	private sealed class Enumerator(
		IServiceProvider provider,
		IAsyncEnumerator<T> inner,
		CancellationTokenSource? linked) : IAsyncEnumerator<T>
	{
		public T Current => inner.Current;

		public ValueTask<bool> MoveNextAsync() =>
			ReferenceEquals(RequestScopeAccessor.Current, provider) ? inner.MoveNextAsync() : MoveNextInScopeAsync();

		public async ValueTask DisposeAsync()
		{
			try
			{
				EnterScopeForThisMethod(provider);
				await inner.DisposeAsync().ConfigureAwait(false);
			}
			finally
			{
				linked?.Dispose();
			}
		}

		private async ValueTask<bool> MoveNextInScopeAsync()
		{
			EnterScopeForThisMethod(provider);
			return await inner.MoveNextAsync().ConfigureAwait(false);
		}
	}

	/// <summary>
	/// Makes <paramref name="provider"/> ambient for the rest of the calling async method, whose return restores the
	/// caller's execution context and so ends it.
	/// </summary>
	[Diagnostics.CodeAnalysis.SuppressMessage(
		"Reliability",
		"CA2000:Dispose objects before losing scope",
		Justification = "The calling async method's restoration of the caller's execution context ends the scope.")]
	internal static void EnterScopeForThisMethod(IServiceProvider provider)
	{
		if (!ReferenceEquals(RequestScopeAccessor.Current, provider))
		{
			_ = RequestScopeAccessor.BeginScope(provider);
		}
	}
}

/// <summary>
/// Wraps an <see cref="IAsyncPagedEnumerable{T}"/> produced by a request pipeline so that the ambient request
/// scope established by <see cref="RequestScopeAccessor"/> is active for the deferred enumeration, the pagination
/// request and the disposal.
/// </summary>
/// <remarks>
/// Without it, the singleton consumers of the paged pipeline would find <see cref="RequestScopeAccessor.Current"/>
/// null for the whole enumeration. A call whose caller already has the provider ambient is the inner sequence's own;
/// any other enters the scope with one <see cref="AsyncLocal{T}"/> write inside an async method.
/// </remarks>
/// <typeparam name="T">The item type.</typeparam>
/// <param name="provider">The request-scoped provider.</param>
/// <param name="inner">The pipeline's paged sequence.</param>
internal sealed class ScopedAsyncPagedEnumerable<T>(
	IServiceProvider provider,
	IAsyncPagedEnumerable<T> inner) : IAsyncPagedEnumerable<T>
{
	public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
	{
		using IDisposable? scope = PipelineServices.EnterScope(provider);
		return new ScopedEnumerator(provider, inner.GetAsyncEnumerator(cancellationToken));
	}

	public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
		ReferenceEquals(RequestScopeAccessor.Current, provider)
			? inner.GetPaginationAsync(cancellationToken)
			: GetPaginationInScopeAsync(cancellationToken);

	public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) =>
		new ScopedAsyncPagedEnumerable<T>(provider, inner.WithStrategy(strategy));

	public ValueTask DisposeAsync() =>
		ReferenceEquals(RequestScopeAccessor.Current, provider) ? inner.DisposeAsync() : DisposeInScopeAsync();

	private async Task<Pagination> GetPaginationInScopeAsync(CancellationToken cancellationToken)
	{
		ScopedAsyncEnumerable<T>.EnterScopeForThisMethod(provider);
		return await inner.GetPaginationAsync(cancellationToken).ConfigureAwait(false);
	}

	private async ValueTask DisposeInScopeAsync()
	{
		ScopedAsyncEnumerable<T>.EnterScopeForThisMethod(provider);
		await inner.DisposeAsync().ConfigureAwait(false);
	}

	private sealed class ScopedEnumerator(
		IServiceProvider provider,
		IAsyncPagedEnumerator<T> inner) : IAsyncPagedEnumerator<T>
	{
		public T Current => inner.Current;

		public ref readonly Pagination Pagination => ref inner.Pagination;

		public PaginationStrategy Strategy => inner.Strategy;

		public ValueTask<bool> MoveNextAsync() =>
			ReferenceEquals(RequestScopeAccessor.Current, provider) ? inner.MoveNextAsync() : MoveNextInScopeAsync();

		public ValueTask DisposeAsync() =>
			ReferenceEquals(RequestScopeAccessor.Current, provider) ? inner.DisposeAsync() : DisposeInScopeAsync();

		private async ValueTask<bool> MoveNextInScopeAsync()
		{
			ScopedAsyncEnumerable<T>.EnterScopeForThisMethod(provider);
			return await inner.MoveNextAsync().ConfigureAwait(false);
		}

		private async ValueTask DisposeInScopeAsync()
		{
			ScopedAsyncEnumerable<T>.EnterScopeForThisMethod(provider);
			await inner.DisposeAsync().ConfigureAwait(false);
		}
	}
}
