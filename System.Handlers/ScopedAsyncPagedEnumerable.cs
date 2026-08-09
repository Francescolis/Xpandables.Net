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

namespace System.Handlers;

/// <summary>
/// Wraps a deferred <see cref="IAsyncEnumerable{T}"/> produced by a request pipeline so that the ambient request
/// scope established by <see cref="RequestScopeAccessor"/> is active for every step of the enumeration.
/// </summary>
internal static class ScopedAsyncEnumerable
{
	/// <summary>
	/// Enumerates <paramref name="sourceFactory"/>'s sequence with <paramref name="provider"/> ambient.
	/// </summary>
	/// <remarks>
	/// The scope is re-established around each individual call rather than once around the whole loop.
	/// <see cref="AsyncLocal{T}"/> mutations made inside an async iterator do not survive a
	/// <see langword="yield" /> <see langword="return"/>: control returns to the consumer, whose execution
	/// context is restored, and the body resumes on that context. Setting the scope once at the top would
	/// therefore only cover the first element.
	/// </remarks>
	public static async IAsyncEnumerable<T> Create<T>(
		IServiceProvider provider,
		Func<IAsyncEnumerable<T>> sourceFactory,
		[EnumeratorCancellation] CancellationToken cancellationToken)
	{
		IAsyncEnumerator<T> enumerator;

		using (RequestScopeAccessor.BeginScope(provider))
		{
			enumerator = sourceFactory().GetAsyncEnumerator(cancellationToken);
		}

		try
		{
			while (true)
			{
				bool moved;

				using (RequestScopeAccessor.BeginScope(provider))
				{
					moved = await enumerator.MoveNextAsync().ConfigureAwait(false);
				}

				if (!moved)
				{
					yield break;
				}

				yield return enumerator.Current;
			}
		}
		finally
		{
			using (RequestScopeAccessor.BeginScope(provider))
			{
				await enumerator.DisposeAsync().ConfigureAwait(false);
			}
		}
	}
}

/// <summary>
/// Wraps an <see cref="IAsyncPagedEnumerable{T}"/> produced by a request pipeline so that the ambient
/// request scope established by <see cref="RequestScopeAccessor"/> is active for every deferred operation.
/// </summary>
/// <remarks>
/// <para>A paged enumerable returned from the mediator is consumed <em>after</em> the dispatching method has
/// returned. Establishing the ambient scope around the dispatch call alone would therefore leave
/// <see cref="RequestScopeAccessor.Current"/> null for the whole enumeration, forcing singleton consumers to
/// fall back to the root provider.</para>
/// <para>The scope is re-established inside each awaited member rather than once in
/// <see cref="GetAsyncEnumerator"/>, so it remains correct even when the enumerator is handed to a different
/// asynchronous flow than the one that created it.</para>
/// </remarks>
/// <typeparam name="T">The element type of the sequence.</typeparam>
/// <param name="provider">The request-scoped service provider to make ambient during enumeration.</param>
/// <param name="inner">The underlying paged sequence produced by the pipeline.</param>
internal sealed class ScopedAsyncPagedEnumerable<T>(
	IServiceProvider provider,
	IAsyncPagedEnumerable<T> inner) : IAsyncPagedEnumerable<T>
{
	/// <inheritdoc />
	public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default)
	{
		using IDisposable scope = RequestScopeAccessor.BeginScope(provider);
		return new ScopedEnumerator(provider, inner.GetAsyncEnumerator(cancellationToken));
	}

	/// <inheritdoc />
	public async Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default)
	{
		using IDisposable scope = RequestScopeAccessor.BeginScope(provider);
		return await inner.GetPaginationAsync(cancellationToken).ConfigureAwait(false);
	}

	/// <inheritdoc />
	public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) =>
		new ScopedAsyncPagedEnumerable<T>(provider, inner.WithStrategy(strategy));

	/// <inheritdoc />
	public async ValueTask DisposeAsync()
	{
		using IDisposable scope = RequestScopeAccessor.BeginScope(provider);
		await inner.DisposeAsync().ConfigureAwait(false);
	}

	private sealed class ScopedEnumerator(
		IServiceProvider provider,
		IAsyncPagedEnumerator<T> inner) : IAsyncPagedEnumerator<T>
	{
		public T Current => inner.Current;

		public ref readonly Pagination Pagination => ref inner.Pagination;

		public PaginationStrategy Strategy => inner.Strategy;

		public async ValueTask<bool> MoveNextAsync()
		{
			using IDisposable scope = RequestScopeAccessor.BeginScope(provider);
			return await inner.MoveNextAsync().ConfigureAwait(false);
		}

		public async ValueTask DisposeAsync()
		{
			using IDisposable scope = RequestScopeAccessor.BeginScope(provider);
			await inner.DisposeAsync().ConfigureAwait(false);
		}
	}
}
