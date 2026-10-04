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
/// <para>The scope is re-established around each step rather than once for the enumeration: a step runs on the
/// consumer's execution context, which does not carry it. A step whose consumer already has the provider ambient is the
/// source's own call; any other enters the scope with one <see cref="AsyncLocal{T}"/> write inside an async method,
/// whose return restores the consumer's context.</para>
/// <para>The source's enumerator is obtained by <see cref="GetAsyncEnumerator"/>, in the scope. The request's token and
/// the enumeration's are both observed; when both can be cancelled, the source linking them is disposed at the end of
/// the enumeration or by its disposal, whichever comes first.</para>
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
		Justification = "The linked source is handed to the enumerator, which disposes it; it is disposed here when the source fails.")]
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

		try
		{
			using (PipelineServices.EnterScope(provider))
			{
				return new Enumerator(provider, source.GetAsyncEnumerator(token), linked);
			}
		}
		catch
		{
			linked?.Dispose();
			throw;
		}
	}

	/// <summary>
	/// Runs <paramref name="step"/> with <paramref name="provider"/> ambient: one write enters the scope, the calling
	/// method's return ends it when the step completes synchronously, and a second write restores the previous value
	/// before an asynchronous step completes.
	/// </summary>
	internal static async ValueTask<TResult> InScopeAsync<TState, TResult>(
		IServiceProvider provider,
		TState state,
		Func<TState, ValueTask<TResult>> step)
	{
		IServiceProvider? previous = RequestScopeAccessor.Exchange(provider);
		ValueTask<TResult> pending = step(state);
		if (pending.IsCompletedSuccessfully)
		{
			return pending.Result;
		}

		try
		{
			return await pending.ConfigureAwait(false);
		}
		finally
		{
			_ = RequestScopeAccessor.Exchange(previous);
		}
	}

	/// <summary>Runs <paramref name="step"/> with <paramref name="provider"/> ambient, as <see cref="InScopeAsync{TState, TResult}"/> does.</summary>
	internal static async ValueTask InScopeAsync<TState>(IServiceProvider provider, TState state, Func<TState, ValueTask> step)
	{
		IServiceProvider? previous = RequestScopeAccessor.Exchange(provider);
		ValueTask pending = step(state);
		if (pending.IsCompletedSuccessfully)
		{
			return;
		}

		try
		{
			await pending.ConfigureAwait(false);
		}
		finally
		{
			_ = RequestScopeAccessor.Exchange(previous);
		}
	}

	private sealed class Enumerator(
		IServiceProvider provider,
		IAsyncEnumerator<T> inner,
		CancellationTokenSource? linked) : IAsyncEnumerator<T>
	{
		[Diagnostics.CodeAnalysis.SuppressMessage(
			"Usage",
			"CA2213:Disposable fields should be disposed",
			Justification = "Disposed once by ReleaseLinked, at the end of the enumeration or by its disposal.")]
		private CancellationTokenSource? _linked = linked;

		public T Current => inner.Current;

		// Passed through when nothing has to be entered or released: the consumer has the scope, and no linked token
		// source waits for the end of the enumeration.
		public ValueTask<bool> MoveNextAsync() =>
			_linked is not null ? MoveNextInScopeAsync()
			: ReferenceEquals(RequestScopeAccessor.Current, provider) ? inner.MoveNextAsync()
			: InScopeAsync(provider, inner, static source => source.MoveNextAsync());

		public ValueTask DisposeAsync() =>
			_linked is not null ? DisposeInScopeAsync()
			: ReferenceEquals(RequestScopeAccessor.Current, provider) ? inner.DisposeAsync()
			: InScopeAsync(provider, inner, static source => source.DisposeAsync());

		private async ValueTask<bool> MoveNextInScopeAsync()
		{
			bool moved = ReferenceEquals(RequestScopeAccessor.Current, provider)
				? await inner.MoveNextAsync().ConfigureAwait(false)
				: await InScopeAsync(provider, inner, static source => source.MoveNextAsync()).ConfigureAwait(false);
			if (!moved)
			{
				ReleaseLinked();
			}

			return moved;
		}

		private async ValueTask DisposeInScopeAsync()
		{
			try
			{
				if (ReferenceEquals(RequestScopeAccessor.Current, provider))
				{
					await inner.DisposeAsync().ConfigureAwait(false);
				}
				else
				{
					await InScopeAsync(provider, inner, static source => source.DisposeAsync()).ConfigureAwait(false);
				}
			}
			finally
			{
				ReleaseLinked();
			}
		}

		private void ReleaseLinked() => Interlocked.Exchange(ref _linked, null)?.Dispose();
	}
}
