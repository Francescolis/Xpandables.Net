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
/// The built-in mediator: every path goes through <see cref="MediatorDispatch"/>, which keeps the request scope
/// ambient for the pipeline.
/// </summary>
internal sealed class Mediator(IServiceProvider provider, IRequestProvider requestProvider) : IMediator
{
	public ValueTask SendAsync<TRequest>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IRequest =>
		MediatorDispatch.SendAsync(provider, request, cancellationToken);

	public ValueTask<TResponse> SendAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IRequest<TResponse> =>
		MediatorDispatch.SendAsync<TRequest, TResponse>(provider, request, cancellationToken);

	public ValueTask<TResponse> SendAsync<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default) =>
		MediatorDispatch.SendAsync(provider, requestProvider, request, cancellationToken);

	public IAsyncEnumerable<TResponse> CreateStreamAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IStreamRequest<TResponse> =>
		MediatorDispatch.CreateStreamAsync<TRequest, TResponse>(provider, request, cancellationToken);

	public IAsyncEnumerable<TResponse> CreateStreamAsync<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default) =>
		MediatorDispatch.CreateStreamAsync(provider, requestProvider, request, cancellationToken);

	public IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TRequest, TResponse>(TRequest request, CancellationToken cancellationToken = default)
		where TRequest : class, IStreamPagedRequest<TResponse> =>
		MediatorDispatch.CreateStreamPagedAsync<TRequest, TResponse>(provider, request, cancellationToken);

	public IAsyncPagedEnumerable<TResponse> CreateStreamPagedAsync<TResponse>(IStreamPagedRequest<TResponse> request, CancellationToken cancellationToken = default) =>
		MediatorDispatch.CreateStreamPagedAsync(provider, requestProvider, request, cancellationToken);
}
