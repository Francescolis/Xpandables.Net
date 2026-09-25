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
	/// Completes the reader synchronously, releasing the stream it owns.
	/// </summary>
	/// <remarks>
	/// A caller that only knows its inner sequence as <see cref="IDisposable"/> - <c>AsyncPagedFactoryEnumerable
	/// &lt;T&gt;.Dispose</c> in System.AsyncPaged/AsyncPagedEnumerable.cs, through
	/// <c>(_inner as IDisposable)?.Dispose()</c>, is one - has no path to <see cref="DisposeAsync"/>. Idempotent
	/// with <see cref="DisposeAsync"/>: whichever call comes first wins, the other is then a no-op.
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
		_ = DisposeCoreAsync().AsTask();
	}

	private async ValueTask DisposeCoreAsync()
	{
		await inner.DisposeAsync().ConfigureAwait(false);

		// Completing the reader releases the content stream, which the reader was created to own. Reached
		// from both Dispose and DisposeAsync, but only ever after inner's own disposal - awaited here,
		// backgrounded from Dispose - has already waited out any in-flight pagination computation.
		await reader.CompleteAsync().ConfigureAwait(false);
	}
}
