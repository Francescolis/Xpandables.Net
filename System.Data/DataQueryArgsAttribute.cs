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
/// Marks a <c>partial</c> type as a compiled-query argument type whose <see cref="IDataQueryArgs"/>
/// plumbing is emitted at compile time by the <c>Xpandables.Generators</c> package: the
/// interface itself, a <see cref="IDataQueryArgs.ReadSlots"/> listing the public properties in
/// declaration order, and a registration of the slot order with a placeholder factory that calls
/// the real constructor with the paging markers in place. That registration is the only way the
/// library learns the shape of the type; it never reflects on one.
/// </summary>
/// <example>
/// <code>
/// [DataQueryArgs]
/// public sealed partial record ProductFilter(decimal MinPrice, int CategoryId, int PageIndex, int PageSize);
/// </code>
/// </example>
/// <remarks>
/// The generator reports an error when the type is not <c>partial</c>, is generic or abstract, or
/// has an <see cref="int"/> property that is neither a constructor parameter nor settable — such a
/// property could not carry a paging marker.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false, AllowMultiple = false)]
public sealed class DataQueryArgsAttribute : Attribute;
