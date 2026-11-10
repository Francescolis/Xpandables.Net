namespace AspNetCore.Net.Tests;

using System.Diagnostics;

using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

/// <summary>A2: the identifiers end up in the event tables' 100-character columns (Xpandables.Events E2a).</summary>
public sealed class EventContextMiddlewareTests
{
	[Theory] // a longer header failed every event append; a rejected one is replaced, never echoed
	[InlineData(100, true)]
	[InlineData(101, false)]
	public async Task CorrelationHeader_LongerThanTheEventColumns_IsRejected(int length, bool kept)
	{
		string value = new('a', length);

		(CorrelationContext seen, HttpContext context) = await InvokeAsync(new() { ["X-Correlation-Id"] = value });

		Assert.Equal(kept, seen.CorrelationId == value);
		Assert.Equal(kept ? length : 32, seen.CorrelationId!.Length);
		Assert.Equal(seen.CorrelationId, context.Response.Headers["X-Correlation-Id"]);
	}

	[Fact] // UseExceptionHandler clears the response, its headers with it, before writing the error
	public async Task CorrelationHeader_SurvivesAResponseClearedBeforeItStarts()
	{
		AsyncLocalCorrelationContextAccessor accessor = new();
		EventContextMiddleware sut = new(accessor, new CountingOptionsMonitor(new EventContextOptions()));
		StartingResponseFeature response = new();
		DefaultHttpContext context = new();
		context.Features.Set<IHttpResponseFeature>(response);
		context.Request.Headers["X-Correlation-Id"] = "abc";

		await sut.InvokeAsync(context, static context =>
		{
			context.Response.Clear();
			return Task.CompletedTask;
		});
		await response.StartAsync();

		Assert.Equal("abc", context.Response.Headers["X-Correlation-Id"]);
	}

	private sealed class StartingResponseFeature : HttpResponseFeature
	{
		private readonly List<(Func<object, Task> Callback, object State)> _starting = [];

		public override void OnStarting(Func<object, Task> callback, object state) => _starting.Add((callback, state));

		public async Task StartAsync()
		{
			foreach ((Func<object, Task> callback, object state) in Enumerable.Reverse(_starting))
			{
				await callback(state);
			}
		}
	}

	[Fact]
	public async Task CausationHeader_WithAControlCharacter_IsRejected()
	{
		(CorrelationContext seen, _) = await InvokeAsync(new() { ["X-Causation-Id"] = "abc\u0001" });

		Assert.Null(seen.CausationId);
	}

	[Fact]
	public async Task RejectedCorrelationHeader_FallsBackToTheActivity()
	{
		using Activity activity = new Activity("a2").SetIdFormat(ActivityIdFormat.W3C).Start();

		(CorrelationContext seen, _) = await InvokeAsync(new() { ["X-Correlation-Id"] = new string('a', 101) });

		Assert.Equal(activity.TraceId.ToHexString(), seen.CorrelationId);
	}

	[Fact] // read per request: a subscription per request would leak, and miss the changes it did not see
	public async Task Options_AreReadPerRequest_WithoutSubscribing()
	{
		AsyncLocalCorrelationContextAccessor accessor = new();
		CountingOptionsMonitor monitor = new(new EventContextOptions { CorrelationIdHeaderName = "X-First" });
		EventContextMiddleware sut = new(accessor, monitor);
		monitor.Value = new EventContextOptions { CorrelationIdHeaderName = "X-Second" };
		DefaultHttpContext context = new();
		context.Request.Headers["X-Second"] = "abc";
		CorrelationContext seen = default;

		await sut.InvokeAsync(context, _ =>
		{
			seen = accessor.Current;
			return Task.CompletedTask;
		});

		Assert.Equal("abc", seen.CorrelationId);
		Assert.Equal(0, monitor.Subscriptions);
	}

	[Fact] // A2: the options were init-only, so the documented Configure<EventContextOptions>(…) could not set them
	public void Options_CanBeConfigured()
	{
		ServiceProvider provider = new ServiceCollection()
			.Configure<EventContextOptions>(options => options.CorrelationIdHeaderName = "X-Correlation-Id")
			.BuildServiceProvider();

		Assert.Equal("X-Correlation-Id", provider.GetRequiredService<IOptions<EventContextOptions>>().Value.CorrelationIdHeaderName);
	}

	[Fact] // no header and no activity: a new identifier, never none
	public async Task NoHeaderNoActivity_IsANewGuid()
	{
		Activity? previous = Activity.Current;
		Activity.Current = null;
		try
		{
			(CorrelationContext seen, HttpContext context) = await InvokeAsync(new());

			Assert.True(Guid.TryParseExact(seen.CorrelationId, "N", out _), seen.CorrelationId);
			Assert.Equal(seen.CorrelationId, context.Response.Headers["X-Correlation-Id"]);
		}
		finally
		{
			Activity.Current = previous;
		}
	}

	[Fact] // only a W3C activity has a trace id; any other id format gives a new identifier
	public async Task NoHeaderHierarchicalActivity_IsANewGuid()
	{
		using Activity activity = new Activity("hierarchical").SetIdFormat(ActivityIdFormat.Hierarchical).Start();

		(CorrelationContext seen, HttpContext context) = await InvokeAsync(new());

		Assert.True(Guid.TryParseExact(seen.CorrelationId, "N", out _), seen.CorrelationId);
		Assert.NotEqual(new string('0', 32), seen.CorrelationId);
		Assert.Equal(seen.CorrelationId, context.Response.Headers["X-Correlation-Id"]);
	}

	[Fact] // defect: the traceparent header (55 characters of trace context) was the correlation id
	public async Task TraceParentHeader_IsNeverTheCorrelation()
	{
		using Activity activity = new Activity("trace-parent").SetIdFormat(ActivityIdFormat.W3C).Start();

		(CorrelationContext seen, HttpContext context) = await InvokeAsync(new() { ["traceparent"] = activity.Id! });

		Assert.Equal(activity.TraceId.ToHexString(), seen.CorrelationId);
		Assert.Equal(32, seen.CorrelationId!.Length);
		Assert.False(context.Response.Headers.ContainsKey("traceparent"));
	}

	private static async Task<(CorrelationContext Seen, HttpContext Context)> InvokeAsync(Dictionary<string, string> headers)
	{
		AsyncLocalCorrelationContextAccessor accessor = new();
		EventContextMiddleware sut = new(accessor, new CountingOptionsMonitor(new EventContextOptions()));
		DefaultHttpContext context = new();
		foreach ((string name, string value) in headers)
		{
			context.Request.Headers[name] = value;
		}

		CorrelationContext seen = default;
		await sut.InvokeAsync(context, _ =>
		{
			seen = accessor.Current;
			return Task.CompletedTask;
		});

		return (seen, context);
	}

	private sealed class CountingOptionsMonitor(EventContextOptions value) : IOptionsMonitor<EventContextOptions>
	{
		public EventContextOptions Value { get; set; } = value;

		public int Subscriptions { get; private set; }

		public EventContextOptions CurrentValue => Value;

		public EventContextOptions Get(string? name) => Value;

		public IDisposable? OnChange(Action<EventContextOptions, string?> listener)
		{
			Subscriptions++;
			return null;
		}
	}
}
