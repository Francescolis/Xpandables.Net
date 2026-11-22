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
namespace System.Sagas;

/// <summary>
/// Thrown when a saga instance changed since it was read: another message updated it first. The inbox rolls the
/// handling back and retries the message, which then applies to the new state.
/// </summary>
public sealed class SagaConcurrencyException : Exception
{
	/// <summary>Initializes the exception with its default message.</summary>
	public SagaConcurrencyException() : base("The saga instance was changed by another message.") { }

	/// <summary>Initializes the exception with a message.</summary>
	/// <param name="message">The message.</param>
	public SagaConcurrencyException(string message) : base(message) { }

	/// <summary>Initializes the exception with a message and its cause.</summary>
	/// <param name="message">The message.</param>
	/// <param name="innerException">The cause.</param>
	public SagaConcurrencyException(string message, Exception innerException) : base(message, innerException) { }

	/// <summary>Gets the instance's id.</summary>
	public Guid SagaId { get; init; }

	/// <summary>Gets the version the update expected.</summary>
	public long ExpectedVersion { get; init; }
}

/// <summary>
/// Thrown, under <see cref="UnexpectedEventPolicy.Defer"/>, for an event the saga does not expect now: the inbox
/// records a failed attempt and delivers the event again after its retry delay.
/// </summary>
public sealed class SagaEventDeferredException : Exception
{
	/// <summary>Initializes the exception with its default message.</summary>
	public SagaEventDeferredException() : base("The saga does not expect the event in its current state; it is deferred.") { }

	/// <summary>Initializes the exception with a message.</summary>
	/// <param name="message">The message.</param>
	public SagaEventDeferredException(string message) : base(message) { }

	/// <summary>Initializes the exception with a message and its cause.</summary>
	/// <param name="message">The message.</param>
	/// <param name="innerException">The cause.</param>
	public SagaEventDeferredException(string message, Exception innerException) : base(message, innerException) { }

	/// <summary>Gets the saga's name.</summary>
	public string? SagaName { get; init; }

	/// <summary>Gets the instance's id, when one was found.</summary>
	public Guid? SagaId { get; init; }
}

/// <summary>Thrown when a saga definition is invalid; raised when the saga is registered.</summary>
public sealed class SagaDefinitionException : Exception
{
	/// <summary>Initializes the exception with its default message.</summary>
	public SagaDefinitionException() : base("The saga definition is invalid.") { }

	/// <summary>Initializes the exception with a message.</summary>
	/// <param name="message">The message.</param>
	public SagaDefinitionException(string message) : base(message) { }

	/// <summary>Initializes the exception with a message and its cause.</summary>
	/// <param name="message">The message.</param>
	/// <param name="innerException">The cause.</param>
	public SagaDefinitionException(string message, Exception innerException) : base(message, innerException) { }
}
