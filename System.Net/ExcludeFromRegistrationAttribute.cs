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
/// Leaves a type out of the registrations the Xpandables generators write: service modules and endpoint routes
/// (<c>AddXServicesGenerated</c>, <c>AddXMinimalEndpointRoutesGenerated</c>), repositories
/// (<c>AddXDataRepositoriesGenerated</c>), event consumers (<c>AddX{Assembly}EventConsumers</c>), handlers
/// (<c>AddX{Assembly}Handlers</c>) and validators (<c>AddX{Assembly}Validators</c>). Register it yourself, or not at all.
/// </summary>
/// <remarks>The generators match the attribute by its name, in any namespace: a project that does not reference
/// Xpandables.Net declares its own <c>ExcludeFromRegistrationAttribute</c>.</remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class ExcludeFromRegistrationAttribute : Attribute;
