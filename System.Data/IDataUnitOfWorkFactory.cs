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
/// Factory for creating <see cref="IDataUnitOfWork"/> instances.
/// </summary>
public interface IDataUnitOfWorkFactory
{
	/// <summary>
	/// Creates a new unit of work asynchronously with an open connection.
	/// </summary>
	/// <remarks>
	/// This method returns a <see cref="ValueTask{TResult}"/> to optimize for the common synchronous case,
	/// avoiding heap allocation when the unit of work is created synchronously (which is typical for
	/// connection-pooled scenarios). The method completes synchronously in most cases.
	/// </remarks>
	/// <param name="cancellationToken">A token to cancel the operation.</param>
	/// <returns>A <see cref="ValueTask{TResult}"/> representing a new unit of work instance.</returns>
	ValueTask<IDataUnitOfWork> CreateAsync(CancellationToken cancellationToken = default);

	/// <summary>
	/// Creates a new unit of work synchronously with an open connection.
	/// </summary>
	/// <returns>A new unit of work instance.</returns>
	IDataUnitOfWork Create();
}
