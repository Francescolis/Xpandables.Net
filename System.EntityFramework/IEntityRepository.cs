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
using Microsoft.EntityFrameworkCore;

namespace Microsoft.EntityFramework;

/// <summary>
/// Interface for repository types. Used for dependency injection registration 
/// and type discovery of repository implementations.
/// </summary>
public interface IEntityRepository
{
	/// <summary>
	/// Asynchronously saves all pending changes.
	/// </summary>
	/// <param name="cancellationToken">A token to observe while waiting for the task to complete.</param>
	/// <returns>A task that represents the asynchronous save operation.</returns>
	/// <exception cref="InvalidOperationException">Thrown when the repository is in an invalid state for saving changes.</exception>
	/// <exception cref="DbUpdateException">Thrown when an error occurs while saving changes to the database.</exception>
	/// <exception cref="TaskCanceledException">Thrown when the operation is canceled.</exception>
	/// <exception cref="OperationCanceledException">Thrown when the operation is canceled.</exception>
	Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
