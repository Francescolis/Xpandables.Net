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

namespace System.States;

/// <summary>
/// Represents an originator that can save and restore its state.
/// </summary>
public interface IOriginator
{
    /// <summary>
    /// Saves the current state of the originator.
    /// </summary>
    /// <returns>A memento containing the saved state.</returns>
    IMemento Save();

    /// <summary>
    /// Restores the state of the originator from the given memento.
    /// </summary>
    /// <param name="memento">The memento containing the state to restore.</param>
    void Restore(IMemento memento);
}

/// <summary>
/// Represents an originator whose state is captured in a memento of a known type.
/// </summary>
/// <remarks>
/// <para>Knowing the memento type is what makes it persistable: a snapshot stores the memento under its
/// registered name (<see cref="MementoNameAttribute"/>, or its type name) with the JSON of that type. A memento
/// written through the empty <see cref="IMemento"/> interface is serialized with the interface's contract —
/// an empty object — and cannot be read back.</para>
/// <para>The non-generic members are implemented for you.</para>
/// </remarks>
/// <typeparam name="TMemento">The type of the memento.</typeparam>
public interface IOriginator<TMemento> : IOriginator
	where TMemento : class, IMemento
{
	/// <summary>
	/// Saves the current state of the originator.
	/// </summary>
	/// <returns>A memento containing the saved state.</returns>
	new TMemento Save();

	/// <summary>
	/// Restores the state of the originator from the given memento.
	/// </summary>
	/// <param name="memento">The memento containing the state to restore.</param>
	void Restore(TMemento memento);

	/// <inheritdoc />
	IMemento IOriginator.Save() => Save();

	/// <inheritdoc />
	/// <exception cref="ArgumentException">The memento is not a <typeparamref name="TMemento"/>.</exception>
	void IOriginator.Restore(IMemento memento) =>
		Restore(memento as TMemento ?? throw new ArgumentException(
			$"Expected a memento of type {typeof(TMemento).Name}, got {memento?.GetType().Name ?? "null"}.", nameof(memento)));
}

