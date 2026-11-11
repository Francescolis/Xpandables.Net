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
namespace System.Data;

/// <summary>
/// The database did not confirm a commit: the transaction may have been committed or rolled back. The work is not run
/// again by the library; read the data back before deciding. <see cref="Exception.InnerException"/> is the provider's
/// failure.
/// </summary>
public sealed class DataCommitOutcomeUnknownException : DataException
{
	/// <summary>Initializes the exception with its default message.</summary>
	public DataCommitOutcomeUnknownException()
		: base(DefaultMessage)
	{
	}

	/// <summary>Initializes the exception with a message.</summary>
	/// <param name="message">The message.</param>
	public DataCommitOutcomeUnknownException(string message)
		: base(message)
	{
	}

	/// <summary>Initializes the exception with a message and the provider's failure.</summary>
	/// <param name="message">The message.</param>
	/// <param name="innerException">The failure of the provider's commit.</param>
	public DataCommitOutcomeUnknownException(string message, Exception innerException)
		: base(message, innerException)
	{
	}

	internal const string DefaultMessage =
		"The database did not confirm the commit: the transaction may have been committed or rolled back. Read the data back before running the work again.";
}
