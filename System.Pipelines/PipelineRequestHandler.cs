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
using System.Requests;
using System.Runtime.CompilerServices;

namespace System.Pipelines;

/// <summary>
/// Represents a sealed class that implements the pipeline request handling mechanism for a given request type.
/// This handler uses a series of decorators, applied in reverse order, to process the request and execute the operation.
/// </summary>
/// <typeparam name="TRequest">The type of the request to be handled, which must implement <see cref="IRequest"/>.</typeparam>
/// <remarks>
/// <para><strong>Thread safety:</strong> The pipeline delegate chain is pre-built at construction time
/// (in the constructor) and stored in immutable fields. Once constructed, this handler is safe for concurrent
/// use from multiple threads. No per-request allocations are made for pipeline assembly.</para>
/// <para>This implementation uses iterative execution with a pre-built delegate chain to eliminate:</para>
/// <list type="bullet">
/// <item>Per-request allocations for decorator chain construction</item>
/// <item>Recursive call overhead</item>
/// <item>Lambda capture allocations in hot paths</item>
/// </list>
/// <para>Decorators are applied in reverse order to maintain expected execution flow.
/// Ensure all decorators and the final handler are thread-safe when this handler is registered as a singleton.</para>
/// </remarks>
public sealed class PipelineRequestHandler<TRequest> :
	IPipelineRequestHandler<TRequest>
	where TRequest : class, IRequest
{
	private readonly IRequestHandler<TRequest> _decoratee;
	private readonly bool _isContextHandler;
	private readonly Func<TRequest, CancellationToken, Task<IExecutionResult>>? _fastPath;
	private readonly Func<RequestContext<TRequest>, CancellationToken, Task<IExecutionResult>>? _pipeline;

	/// <summary>
	/// Initializes a new instance of the <see cref="PipelineRequestHandler{TRequest}"/> class.
	/// </summary>
	/// <param name="decoratee">The final handler in the pipeline that processes the request.</param>
	/// <param name="decorators">The collection of decorators to apply to the pipeline.</param>
	public PipelineRequestHandler(
		IRequestHandler<TRequest> decoratee,
		IEnumerable<IPipelineDecorator<TRequest>> decorators)
	{
		ArgumentNullException.ThrowIfNull(decoratee);
		ArgumentNullException.ThrowIfNull(decorators);

		_decoratee = decoratee;
		_isContextHandler = decoratee is IRequestContextHandler<TRequest>;

		// Materialize decorators once at construction time to avoid per-request allocations.
		IPipelineDecorator<TRequest>[] decoratorArray = decorators as IPipelineDecorator<TRequest>[]
			?? [.. decorators];

		// Optimize: if no decorators, create fast path that bypasses pipeline machinery
		if (decoratorArray.Length == 0)
		{
			_fastPath = _isContextHandler
				? (req, ct) => ((IRequestContextHandler<TRequest>)_decoratee).HandleAsync(new RequestContext<TRequest>(req), ct)
				: (req, ct) => _decoratee.HandleAsync(req, ct);
		}
		else
		{
			if (decoratorArray.Length > 1)
			{
				Array.Reverse(decoratorArray);
			}

			_pipeline = BuildPipeline(decoratorArray);
		}
	}

	/// <inheritdoc />
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	public Task<IExecutionResult> HandleAsync(TRequest request, CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(request);

		// Fast path: no decorators - bypass all pipeline machinery
		if (_fastPath is not null)
		{
			return _fastPath(request, cancellationToken);
		}

		// Standard path: execute pre-built pipeline
		RequestContext<TRequest> context = new(request);
		if (_pipeline is null)
		{
			throw new InvalidOperationException("Pipeline execution delegate is not configured.");
		}

		return _pipeline(context, cancellationToken);
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private Func<RequestContext<TRequest>, CancellationToken, Task<IExecutionResult>> BuildPipeline(
		IPipelineDecorator<TRequest>[] decorators)
	{
		Func<RequestContext<TRequest>, CancellationToken, Task<IExecutionResult>> current = _isContextHandler
			? (ctx, ct) => ((IRequestContextHandler<TRequest>)_decoratee).HandleAsync(ctx, ct)
			: (ctx, ct) => _decoratee.HandleAsync(ctx.Request, ct);

		for (int i = decorators.Length - 1; i >= 0; i--)
		{
			IPipelineDecorator<TRequest> decorator = decorators[i];
			Func<RequestContext<TRequest>, CancellationToken, Task<IExecutionResult>> next = current;

			current = (ctx, ct) =>
			{
#pragma warning disable IDE0039 // Use local function
				RequestHandler nextHandler = innerCt => next(ctx, innerCt);
#pragma warning restore IDE0039 // Use local function
				return decorator.HandleAsync(ctx, nextHandler, ct);
			};
		}

		return current;
	}
}
