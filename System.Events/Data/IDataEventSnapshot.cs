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
namespace System.Events.Data;

/// <summary>
/// Represents a snapshot of an entity event, providing access to the event's owner information.
/// </summary>
public interface IDataEventSnapshot : IDataEvent
{
    /// <summary>
    /// Gets the owner of the event entity snapshot.
    /// </summary>
    Guid OwnerId { get; }

    /// <summary>Gets the version of the owner's stream the snapshot was taken at; <c>-1</c> when unknown.</summary>
    long StreamVersion => -1;

    /// <summary>Gets the owner's business version when the snapshot was taken; <c>0</c> when unknown.</summary>
    int BusinessVersion { get; }

    /// <summary>
    /// Gets the JSON data associated with this instance.
    /// </summary>
    string EventData { get; }
}