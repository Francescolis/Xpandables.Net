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
/// The built-in pipeline behaviors a generated <c>AddX{Assembly}Handlers(IServiceCollection, HandlerBehaviors)</c>
/// registers, with closed types, for each request of its assembly.
/// </summary>
[Flags]
public enum HandlerBehaviors
{
	/// <summary>No built-in behavior.</summary>
	None = 0,

	/// <summary>The exception behavior, for every request.</summary>
	Exception = 1,

	/// <summary>The authorization behavior, for the requests implementing <see cref="IAuthorizedRequest"/>.</summary>
	Authorization = 2,

	/// <summary>The caching behavior, for the void and response requests implementing <see cref="ICacheableRequest"/>.</summary>
	Caching = 4,
	/// <summary>The validation behavior (Xpandables.AspNetCore.Net), for the response requests implementing
	/// <c>IRequiresValidation</c>; registered only when the application references Xpandables.AspNetCore.Net.</summary>
	Validation = 8,
	/// <summary>The unit-of-work behavior (Xpandables.AspNetCore.Net), for the response requests implementing
	/// <c>IRequiresDataUnitOfWork</c>; registered only when the application references Xpandables.AspNetCore.Net.</summary>
	DataUnitOfWork = 16,
}
