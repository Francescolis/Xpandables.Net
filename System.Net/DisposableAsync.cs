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
/// The default implementation for <see cref="IAsyncDisposable"/> interface.
/// Every derived class should override the <see cref="DisposeAsync(bool)"/> 
/// to match its requirement.
/// This is an <see langword="abstract"/> and serializable class.
/// </summary>
[Serializable]
public abstract class DisposableAsync : IAsyncDisposable
{
	// Set by the first public DisposeAsync call; later and concurrent calls return without running the
	// disposal. Separate from _isDisposed because derived overrides check IsDisposed before releasing
	// and must still see false while the one real disposal runs.
	private int _disposeStarted;
	private volatile bool _isDisposed;

	/// <summary>
	/// Gets a value indicating whether this instance is disposed.
	/// </summary>
	/// <value>
	///  <c>true</c> once the base <see cref="DisposeAsync(bool)"/> has run; otherwise, <c>false</c>.
	/// </value>
	protected bool IsDisposed => _isDisposed;

	/// <summary>
	/// Public Implementation of DisposeAsync according to .NET 
	/// Framework Design Guidelines
	/// callable by consumers.
	/// Do not make this method virtual.
	/// A derived class should not be able to override this method.
	/// </summary>
	/// <remarks>
	/// <para>
	/// This object will be cleaned up by the Dispose method.
	/// Therefore, you should call GC.SuppressFinalize to take this 
	/// object off the finalization queue
	/// and prevent finalization code for this object from executing 
	/// a second time only if the finalizer is overridden.
	/// </para>
	/// <para>Always use SuppressFinalize() in case a subclass 
	/// of this type implements a finalizer.</para>
	/// <para>Only the first call runs the disposal; every later or concurrent call completes at once, without waiting
	/// for it, even when the first one failed: a disposal that failed is not attempted again.</para>
	/// </remarks>
	public async ValueTask DisposeAsync()
	{
		if (Interlocked.Exchange(ref _disposeStarted, 1) != 0)
		{
			return;
		}

		await DisposeAsync(true).ConfigureAwait(false);
		GC.SuppressFinalize(this);
	}

	/// <summary>
	/// Protected implementation of Dispose pattern.
	/// When overridden in derived classes, this method 
	/// get called when the instance will be disposed.
	/// </summary>
	/// <param name="disposing"><see langword="true"/> 
	/// to release both managed and unmanaged resources;
	/// <see langword="false"/> to release only unmanaged resources.
	/// </param>
	/// <remarks>
	/// <list type="bulleted">
	/// <see cref="DisposeAsync(bool)"/> executes in two distinct scenarios.
	/// <item>If <paramref name="disposing"/> equals <c>true</c>, 
	/// the method has been called directly
	/// or indirectly by a user's code. Managed and unmanaged resources 
	/// can be disposed.</item>
	/// <item>If <paramref name="disposing"/> equals <c>false</c>, 
	/// the method has been called
	/// by the runtime from inside the finalizer and you should 
	/// not reference other objects.
	/// Only unmanaged resources can be disposed.</item></list>
	/// </remarks>
	protected virtual async ValueTask DisposeAsync(bool disposing)
	{
		if (_isDisposed)
		{
			return;
		}

		if (disposing)
		{
			// Release all managed resources here
			// Need to unregister/detach yourself from the events.
			// Always make sure the object is not null first before trying to
			// unregister/detach them!
			// Failure to unregister can be a BIG source of memory leaks
		}

		// Release all unmanaged resources here and override a finalizer below.
		// Set large fields to null.

		// Dispose has been called.
		_isDisposed = true;

		// If it is available, make the call to the
		// base class's DisposeAsync(boolean) method

		await Task.CompletedTask.ConfigureAwait(false);
	}
}
