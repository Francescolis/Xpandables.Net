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

using System.Diagnostics.CodeAnalysis;

namespace System.Handlers;

/// <summary>
/// Base marker interface for all request types.
/// </summary>
[SuppressMessage("Design", "CA1040:Avoid empty interfaces", Justification = "Marker interface by design.")]
public interface IRequestBase { }

/// <summary>
/// Represents a void request marker interface.
/// </summary>
[SuppressMessage("Design", "CA1040:Avoid empty interfaces", Justification = "Marker interface by design.")]
public interface IRequest : IRequestBase { }

/// <summary>
/// Represents a request that returns a response of the specified type when processed.
/// </summary>
/// <typeparam name="TResponse">The type of the response produced by the request.</typeparam>
[SuppressMessage("Design", "CA1040:Avoid empty interfaces", Justification = "Marker interface by design.")]
public interface IRequest<out TResponse> : IRequestBase;

/// <summary>
/// Represents a stream request that returns an <see cref="Collections.Generic.IAsyncEnumerable{T}"/> of the specified type when processed.
/// </summary>
/// <typeparam name="TResponse">The type of the items produced by the request stream.</typeparam>
[SuppressMessage("Design", "CA1040:Avoid empty interfaces", Justification = "Marker interface by design.")]
public interface IStreamRequest<out TResponse> : IRequestBase;

/// <summary>
/// Represents a paged stream request that returns an <see cref="Collections.Generic.IAsyncPagedEnumerable{T}"/> of the specified type.
/// </summary>
/// <typeparam name="TResponse">The type of the items produced by the paged stream.</typeparam>
[SuppressMessage("Design", "CA1040:Avoid empty interfaces", Justification = "Marker interface by design.")]
public interface IStreamPagedRequest<out TResponse> : IRequestBase;
