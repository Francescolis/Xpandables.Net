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
namespace System;

/// <summary>
/// Restores an <see cref="AsyncLocal{T}"/> slot to the value it held before a scope began.
/// </summary>
/// <remarks>Disposing more than once has no further effect, so a late second dispose cannot clobber a value set
/// by a later scope.</remarks>
/// <typeparam name="T">The type of the value held by the slot.</typeparam>
/// <param name="slot">The async-local slot to restore.</param>
/// <param name="previous">The value to put back into <paramref name="slot"/> on dispose.</param>
internal sealed class AsyncLocalScope<T>(AsyncLocal<T> slot, T previous) : IDisposable
{
	private bool _disposed;

	/// <summary>
	/// Sets <paramref name="slot"/> to <paramref name="value"/> and returns a scope that restores the value the slot
	/// held before.
	/// </summary>
	/// <param name="slot">The async-local slot to set.</param>
	/// <param name="value">The value to hold for the duration of the scope.</param>
	/// <returns>The scope to dispose when the value no longer applies.</returns>
	internal static AsyncLocalScope<T> Begin(AsyncLocal<T> slot, T value)
	{
		AsyncLocalScope<T> scope = new(slot, slot.Value!);
		slot.Value = value;
		return scope;
	}

	/// <inheritdoc/>
	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}

		_disposed = true;
		slot.Value = previous;
	}
}
