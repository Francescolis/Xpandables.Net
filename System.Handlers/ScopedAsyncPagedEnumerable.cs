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
			: ScopedAsyncEnumerable<T>.InScopeAsync(
				provider, (inner, cancellationToken), static state => new ValueTask<Pagination>(state.inner.GetPaginationAsync(state.cancellationToken))).AsTask();

	public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) =>
		new ScopedAsyncPagedEnumerable<T>(provider, inner.WithStrategy(strategy));

	public ValueTask DisposeAsync() =>
		ReferenceEquals(RequestScopeAccessor.Current, provider)
			? inner.DisposeAsync()
			: ScopedAsyncEnumerable<T>.InScopeAsync(provider, inner, static source => source.DisposeAsync());

	private sealed class ScopedEnumerator(
		IServiceProvider provider,
		IAsyncPagedEnumerator<T> inner) : IAsyncPagedEnumerator<T>
	{
		public T Current => inner.Current;

		public ref readonly Pagination Pagination => ref inner.Pagination;

		public PaginationStrategy Strategy => inner.Strategy;

		public ValueTask<bool> MoveNextAsync() =>
			ReferenceEquals(RequestScopeAccessor.Current, provider)
				? inner.MoveNextAsync()
				: ScopedAsyncEnumerable<T>.InScopeAsync(provider, inner, static source => source.MoveNextAsync());

		public ValueTask DisposeAsync() =>
			ReferenceEquals(RequestScopeAccessor.Current, provider)
				? inner.DisposeAsync()
				: ScopedAsyncEnumerable<T>.InScopeAsync(provider, inner, static source => source.DisposeAsync());
	}
}
