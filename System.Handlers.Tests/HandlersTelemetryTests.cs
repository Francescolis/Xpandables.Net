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
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Results;

using Microsoft.Extensions.DependencyInjection;

namespace System.Handlers.Tests;

/// <summary>The tests that attach a listener to <c>Xpandables.Handlers</c>: they run alone, after the parallel tests, so
/// that no other test sees a listener (the zero-allocation tests of the mediator need none).</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HandlersTelemetryCollection
{
	public const string Name = "Xpandables.Handlers telemetry";
}

/// <summary>H1: one span and one duration measurement per request the mediator sends; nothing when nothing listens.</summary>
[Collection(HandlersTelemetryCollection.Name)]
public sealed class HandlersTelemetryTests
{
	private const string Source = "Xpandables.Handlers";

	private sealed class Spans : IDisposable
	{
		private readonly ActivityListener _listener;

		public Spans()
		{
			_listener = new ActivityListener
			{
				ShouldListenTo = source => source.Name == Source,
				Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
				ActivityStopped = Stopped.Enqueue,
			};
			ActivitySource.AddActivityListener(_listener);
		}

		public ConcurrentQueue<Activity> Stopped { get; } = new();

		public void Dispose() => _listener.Dispose();
	}

	[Fact]
	public async Task Send_WithAListener_EmitsOneInternalSpanNamedAfterTheRequest()
	{
		await using ServiceProvider provider = Build();
		using var spans = new Spans();

		string response = await provider.GetRequiredService<IMediator>().SendAsync<TracedQuery, string>(new TracedQuery());

		Assert.Equal("traced", response);
		Activity span = Assert.Single(spans.Stopped);
		Assert.Equal("handle TracedQuery", span.OperationName);
		Assert.Equal(ActivityKind.Internal, span.Kind);
		Assert.Equal(nameof(TracedQuery), span.GetTagItem("xpandables.request.name"));
		Assert.Equal(ActivityStatusCode.Unset, span.Status);
	}

	[Fact]
	public async Task VoidAndConvenienceOverloads_EmitTheirSpans()
	{
		await using ServiceProvider provider = Build();
		using var spans = new Spans();
		IMediator mediator = provider.GetRequiredService<IMediator>();

		await mediator.SendAsync(new TracedCommand());
		_ = await mediator.SendAsync<string>(new TracedQuery());

		Assert.Equal(["handle TracedCommand", "handle TracedQuery"], spans.Stopped.Select(span => span.OperationName).Order());
	}

	[Fact]
	public async Task FailingHandler_SetsTheErrorStatusAndType()
	{
		await using ServiceProvider provider = Build();
		using var spans = new Spans();

		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			provider.GetRequiredService<IMediator>().SendAsync(new FailingTracedCommand()).AsTask());

		Activity span = Assert.Single(spans.Stopped);
		Assert.Equal(ActivityStatusCode.Error, span.Status);
		Assert.Equal(typeof(InvalidOperationException).FullName, span.GetTagItem("error.type"));
		Assert.Contains(span.Events, e => e.Name == "exception");
	}

	[Fact]
	public async Task FailedResult_SetsTheErrorTypeToItsStatusCode()
	{
		await using ServiceProvider provider = Build();
		using var spans = new Spans();

		Result result = await provider.GetRequiredService<IMediator>().SendAsync<ConflictQuery, Result>(new ConflictQuery());

		Assert.True(result.IsFailure);
		Activity span = Assert.Single(spans.Stopped);
		Assert.Equal(ActivityStatusCode.Error, span.Status);
		Assert.Equal("409", span.GetTagItem("error.type"));
	}

	[Fact]
	public async Task Send_RecordsOneDuration_TaggedWithTheRequestName()
	{
		await using ServiceProvider provider = Build();
		var measured = new ConcurrentQueue<(double Value, object? Request)>();
		using var listener = new MeterListener
		{
			InstrumentPublished = (instrument, meterListener) =>
			{
				if (instrument.Meter.Name == Source && instrument.Name == "xpandables.handlers.duration")
				{
					meterListener.EnableMeasurementEvents(instrument);
				}
			},
		};
		listener.SetMeasurementEventCallback<double>((_, value, tags, _) =>
		{
			object? request = null;
			foreach (KeyValuePair<string, object?> tag in tags)
			{
				if (tag.Key == "xpandables.request.name")
				{
					request = tag.Value;
				}
			}

			measured.Enqueue((value, request));
		});
		listener.Start();

		await provider.GetRequiredService<IMediator>().SendAsync(new TracedCommand());

		(double value, object? request) = Assert.Single(measured);
		Assert.True(value >= 0);
		Assert.Equal(nameof(TracedCommand), request);
	}

	[Fact]
	public async Task AThrowingListener_DoesNotFailTheRequest()
	{
		await using ServiceProvider provider = Build();
		using var listener = new ActivityListener
		{
			ShouldListenTo = source => source.Name == Source,
			Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
			ActivityStarted = _ => throw new InvalidOperationException("listener"),
			ActivityStopped = _ => throw new InvalidOperationException("listener"),
		};
		ActivitySource.AddActivityListener(listener);

		Assert.Equal("traced", await provider.GetRequiredService<IMediator>().SendAsync<TracedQuery, string>(new TracedQuery()));
	}

	[Fact]
	public async Task NothingListening_ASendAllocatesNothing()
	{
		await using ServiceProvider provider = Build();
		await using AsyncServiceScope scope = provider.CreateAsyncScope();
		IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
		var query = new TracedQuery();

		// Two sends first: the container compiles its accessor for the handler on the second resolution.
		_ = await mediator.SendAsync<TracedQuery, string>(query);
		_ = await mediator.SendAsync<TracedQuery, string>(query);

		long before = GC.GetAllocatedBytesForCurrentThread();
		ValueTask<string> pending = mediator.SendAsync<TracedQuery, string>(query);
		long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

		Assert.Equal("traced", await pending);
		Assert.Equal(0, allocated);
	}

	private static ServiceProvider Build()
	{
		var services = new ServiceCollection();
		services.AddXMediator();
		services.AddXHandlerOptions(options => options with { FlowRequestScope = false });
		services.AddXRequestHandler<TracedQuery, string, TracedQueryHandler>();
		services.AddXRequestHandler<TracedCommand, TracedCommandHandler>();
		services.AddXRequestHandler<FailingTracedCommand, FailingTracedCommandHandler>();
		services.AddXRequestHandler<ConflictQuery, Result, ConflictQueryHandler>();
		return services.BuildServiceProvider();
	}
}

public sealed record TracedQuery : IRequest<string>;

public sealed class TracedQueryHandler : IRequestHandler<TracedQuery, string>
{
	public ValueTask<string> HandleAsync(TracedQuery request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult("traced");
}

public sealed record TracedCommand : IRequest;

public sealed class TracedCommandHandler : IRequestHandler<TracedCommand>
{
	public ValueTask HandleAsync(TracedCommand request, CancellationToken cancellationToken = default) => default;
}

public sealed record FailingTracedCommand : IRequest;

public sealed class FailingTracedCommandHandler : IRequestHandler<FailingTracedCommand>
{
	public ValueTask HandleAsync(FailingTracedCommand request, CancellationToken cancellationToken = default) =>
		throw new InvalidOperationException("boom");
}

public sealed record ConflictQuery : IRequest<Result>;

public sealed class ConflictQueryHandler : IRequestHandler<ConflictQuery, Result>
{
	public ValueTask<Result> HandleAsync(ConflictQuery request, CancellationToken cancellationToken = default) =>
		ValueTask.FromResult(Result.Failure(HttpStatusCode.Conflict));
}
