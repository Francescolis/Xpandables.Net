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

using System.IO.Pipelines;

namespace System.Collections.Generic;

/// <summary>
/// Wraps a paged sequence together with the <see cref="PipeReader"/> it reads from, so that completing the
/// reader — and with it the underlying stream — happens when the sequence is disposed.
/// </summary>
/// <remarks>
/// A <see cref="PipeReader"/> built over an HTTP content stream has no other owner: the deserializer treats it as
/// borrowed, and the sequence handed back to the caller used to hold no reference to it at all. Every read of a
/// paged JSON response therefore left the response body open until the finalizer ran.
/// </remarks>
/// <typeparam name="T">The element type of the sequence.</typeparam>
internal sealed class OwningAsyncPagedEnumerable<T>(
	IAsyncPagedEnumerable<T> inner,
	PipeReader reader) : IAsyncPagedEnumerable<T>, IDisposable
{
	private int _disposed;

	/// <inheritdoc />
	public IAsyncPagedEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
		inner.GetAsyncEnumerator(cancellationToken);

	/// <inheritdoc />
	public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
		inner.GetPaginationAsync(cancellationToken);

	/// <inheritdoc />
	public IAsyncPagedEnumerable<T> WithStrategy(PaginationStrategy strategy) =>
		new OwningAsyncPagedEnumerable<T>(inner.WithStrategy(strategy), reader);

	/// <inheritdoc />
	public ValueTask DisposeAsync() =>
		Interlocked.Exchange(ref _disposed, 1) != 0 ? default : DisposeCoreAsync();

	/// <summary>
	/// Requests that the reader be completed, releasing the stream it owns.
	/// </summary>
	/// <remarks>
	/// A caller that only knows its inner sequence as <see cref="IDisposable"/> - <c>AsyncPagedFactoryEnumerable
	/// &lt;T&gt;.Dispose</c> in System.AsyncPaged/AsyncPagedEnumerable.cs, through
	/// <c>(_inner as IDisposable)?.Dispose()</c>, is one - has no path to <see cref="DisposeAsync"/>. Idempotent
	/// with <see cref="DisposeAsync"/>: whichever call comes first wins, the other is then a no-op.
	/// <para>This method itself returns immediately; it does not wait for the reader to actually complete. The
	/// reader is completed once any pagination computation that was in flight at the time of this call ends -
	/// which, for a computation that ignores cancellation, can be well after this method has returned. That
	/// completion runs as a background task nothing here awaits: a failure disposing the inner sequence is
	/// recorded on that sequence's own shared <c>Core</c>, so a sibling view's <see cref="DisposeAsync"/> - one
	/// that is still concurrently waiting on that same disposal - may observe it there, but this caller never
	/// does; a failure completing this wrapper's own reader is not recorded anywhere. The background task is marked
	/// observed, so neither failure is reported to <see cref="TaskScheduler.UnobservedTaskException"/>. A <see cref="DisposeAsync"/> call made on this same instance after this one has already run does
	/// not wait for that background completion either: the idempotency guard above short-circuits it to an
	/// already-completed <see cref="ValueTask"/>.</para>
	/// </remarks>
	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}

		// inner's synchronous Dispose() (AsyncPagedEnumerable<T>.Dispose -> Core.Dispose) only cancels an
		// in-flight pagination computation and defers releasing the source until that computation ends; it
		// does not wait for it. Completing the reader right after it returns could race that still-running
		// computation's own read of the same reader - the read observing a disposed stream or buffer segments
		// StreamPipeReader.Complete already returned to the pool. DisposeCoreAsync waits correctly: it goes
		// through inner.DisposeAsync(), which does await the in-flight computation before releasing the
		// source. Running it as a background continuation - rather than duplicating that wait here - keeps
		// Dispose itself non-blocking, matching Core.Dispose's own "releases once the computation ends, does
		// not wait for it" contract.
		// Nothing awaits this task, so a failure would surface only as UnobservedTaskException once it is
		// collected; reading Exception marks it observed, as Core does for its own background release.
		_ = DisposeCoreAsync().AsTask().ContinueWith(
			static task => _ = task.Exception,
			CancellationToken.None,
			TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
			TaskScheduler.Default);
	}

	private async ValueTask DisposeCoreAsync()
	{
		try
		{
			await inner.DisposeAsync().ConfigureAwait(false);
		}
		finally
		{
			// Completing the reader releases the content stream, which the reader was created to own. Reached
			// from both Dispose and DisposeAsync, but only ever after inner's own disposal - awaited here,
			// backgrounded from Dispose - has already waited out any in-flight pagination computation. The
			// finally runs it even when inner.DisposeAsync() throws, so a faulty inner sequence does not leak
			// the stream underneath it.
			await reader.CompleteAsync().ConfigureAwait(false);
		}
	}
}
