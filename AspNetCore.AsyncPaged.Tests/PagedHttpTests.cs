using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCore.AsyncPaged.Tests;

/// <summary>The HTTP side of a paged response (spec D8): the next page linked, the envelope declared, the sequence released.</summary>
public sealed class PagedHttpTests
{
	[Fact]
	public async Task Result_WithAContinuationToken_LinksTheNextPage_KeepingTheOtherParameters()
	{
		string token = ContinuationToken.ForOffset(2).Format();
		IAsyncPagedEnumerable<int> page = AsyncEnumerable.Range(1, 2).ToAsyncPagedEnumerable(Pagination.Create(2, 1, token, 5));
		DefaultHttpContext httpContext = Request("?pageSize=2&continuationToken=old&sort=name");

		await new AsyncPagedResult<int>(page, new TestJsonContext()).ExecuteAsync(httpContext);

		Assert.Equal(
			$"<https://api.example.test/v1/orders?pageSize=2&sort=name&continuationToken={token}>; rel=\"next\"",
			httpContext.Response.Headers.Link.ToString());
	}

	[Fact]
	public async Task Result_WithoutAContinuationToken_HasNoLink()
	{
		IAsyncPagedEnumerable<int> page = AsyncEnumerable.Range(1, 2).ToAsyncPagedEnumerable(Pagination.Create(2, 1, null, 2));
		DefaultHttpContext httpContext = Request("?pageSize=2");

		await new AsyncPagedResult<int>(page, new TestJsonContext()).ExecuteAsync(httpContext);

		Assert.Equal(0, httpContext.Response.Headers.Link.Count);
	}

	[Fact]
	public async Task Result_UsesTheConfiguredParameterName()
	{
		IAsyncPagedEnumerable<int> page = AsyncEnumerable.Range(1, 2).ToAsyncPagedEnumerable(Pagination.Create(2, 1, "abc", 5));
		DefaultHttpContext httpContext = Request("?after=old");
		httpContext.RequestServices = new ServiceCollection()
			.Configure<AsyncPagedLinkOptions>(options => options.ContinuationTokenParameter = "after")
			.BuildServiceProvider();

		await new AsyncPagedResult<int>(page, new TestJsonContext()).ExecuteAsync(httpContext);

		Assert.Equal("<https://api.example.test/v1/orders?after=abc>; rel=\"next\"", httpContext.Response.Headers.Link.ToString());
	}

	[Fact]
	public void WithXAsyncPagedSupport_DeclaresTheEnvelopeAndTheProblem_AndAddsTheFilter()
	{
		var builder = new ConventionsBuilder();
		_ = builder.WithXAsyncPagedSupport<ConventionsBuilder, string>();
		var endpoint = new RouteEndpointBuilder(_ => Task.CompletedTask, RoutePatternFactory.Parse("/orders"), 0);

		foreach (Action<EndpointBuilder> convention in builder.Conventions)
		{
			convention(endpoint);
		}

		IProducesResponseTypeMetadata[] produces = [.. endpoint.Metadata.OfType<IProducesResponseTypeMetadata>()];
		Assert.Equal(2, produces.Length);
		Assert.Equal((200, typeof(AsyncPagedEnvelope<string>)), (produces[0].StatusCode, produces[0].Type));
		Assert.Equal(["application/json"], produces[0].ContentTypes);
		// The filter answers a token or a page size the client got wrong with 400 problem+json.
		Assert.Equal((400, typeof(Microsoft.AspNetCore.Mvc.ProblemDetails)), (produces[1].StatusCode, produces[1].Type));
		Assert.Equal(["application/problem+json"], produces[1].ContentTypes);
		Assert.Single(endpoint.FilterFactories);
	}

	[Fact]
	public async Task Filter_WithoutAJsonContext_DisposesTheSequence()
	{
		var paged = new DisposalTrackingPaged();
		var filter = new AsyncPagedEndpointFilter<int>();
		DefaultHttpContext httpContext = new() { RequestServices = new ServiceCollection().BuildServiceProvider() };
		EndpointFilterInvocationContext context = EndpointFilterInvocationContext.Create(httpContext, Array.Empty<object>());

		await Assert.ThrowsAsync<InvalidOperationException>(() => filter.InvokeAsync(context, _ => new ValueTask<object?>(paged)).AsTask());

		Assert.True(paged.Disposed);
	}

	[Fact]
	public async Task Result_RefusedWith400_HasNoLink()
	{
		DefaultHttpContext httpContext = Request("?pageSize=2");

		await new AsyncPagedResult<int>(new FailingPaged(new CursorTokenException("bad token")), new TestJsonContext()).ExecuteAsync(httpContext);

		Assert.Equal(400, httpContext.Response.StatusCode);
		Assert.Equal(0, httpContext.Response.Headers.Link.Count);
	}

	[Fact]
	public async Task Result_Failing500_HasNoLink()
	{
		DefaultHttpContext httpContext = Request("?pageSize=2");

		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			new AsyncPagedResult<int>(new FailingPaged(new InvalidOperationException("boom")), new TestJsonContext()).ExecuteAsync(httpContext));

		Assert.Equal(500, httpContext.Response.StatusCode);
		Assert.Equal(0, httpContext.Response.Headers.Link.Count);
	}

	private const string DescribedBy = "<https://api.example.test/schema>; rel=\"describedby\"";

	[Fact] // the result replaced the Link header the application set
	public async Task Result_AddsItsNextLink_ToTheApplicationsLinkValues()
	{
		IAsyncPagedEnumerable<int> page = AsyncEnumerable.Range(1, 2).ToAsyncPagedEnumerable(Pagination.Create(2, 1, "abc", 5));
		DefaultHttpContext httpContext = Request("?pageSize=2");
		httpContext.Response.Headers.Link = DescribedBy;

		await new AsyncPagedResult<int>(page, new TestJsonContext()).ExecuteAsync(httpContext);

		string[] links = [.. httpContext.Response.Headers.Link.OfType<string>()];
		Assert.Equal([DescribedBy, "<https://api.example.test/v1/orders?pageSize=2&continuationToken=abc>; rel=\"next\""], links);
	}

	[Theory] // a failed answer removed every Link value, the application's included
	[InlineData(true)]
	[InlineData(false)]
	public async Task Result_RefusedOrFailing_RemovesOnlyItsNextLink(bool refused)
	{
		DefaultHttpContext httpContext = Request("?pageSize=2");
		httpContext.Response.Headers.Link = DescribedBy;
		var result = new AsyncPagedResult<int>(
			new FailingPaged(refused ? new CursorTokenException("bad token") : new InvalidOperationException("boom")),
			new TestJsonContext());

		if (refused)
		{
			await result.ExecuteAsync(httpContext);
		}
		else
		{
			await Assert.ThrowsAsync<InvalidOperationException>(() => result.ExecuteAsync(httpContext));
		}

		Assert.Equal(refused ? 400 : 500, httpContext.Response.StatusCode);
		string[] links = [.. httpContext.Response.Headers.Link.OfType<string>()];
		Assert.Equal([DescribedBy], links);
	}

	private static DefaultHttpContext Request(string query)
	{
		DefaultHttpContext httpContext = new();
		httpContext.Request.Scheme = "https";
		httpContext.Request.Host = new HostString("api.example.test");
		httpContext.Request.PathBase = "/v1";
		httpContext.Request.Path = "/orders";
		httpContext.Request.QueryString = new QueryString(query);
		httpContext.Response.Body = new MemoryStream();
		return httpContext;
	}

	private sealed class ConventionsBuilder : IEndpointConventionBuilder
	{
		public List<Action<EndpointBuilder>> Conventions { get; } = [];

		public void Add(Action<EndpointBuilder> convention) => Conventions.Add(convention);
	}

	private sealed class DisposalTrackingPaged : IAsyncPagedEnumerable<int>
	{
		private readonly IAsyncPagedEnumerable<int> _inner = AsyncEnumerable.Range(1, 2).ToAsyncPagedEnumerable(2);

		public bool Disposed { get; private set; }

		public IAsyncPagedEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) => _inner.GetAsyncEnumerator(cancellationToken);

		public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) => _inner.GetPaginationAsync(cancellationToken);

		public IAsyncPagedEnumerable<int> WithStrategy(PaginationStrategy strategy) => this;

		public ValueTask DisposeAsync()
		{
			Disposed = true;
			return _inner.DisposeAsync();
		}
	}

	// A page with a continuation token whose enumeration fails before the first item.
	private sealed class FailingPaged(Exception failure) : IAsyncPagedEnumerable<int>
	{
		public IAsyncPagedEnumerator<int> GetAsyncEnumerator(CancellationToken cancellationToken = default) => throw failure;

		public Task<Pagination> GetPaginationAsync(CancellationToken cancellationToken = default) =>
			Task.FromResult(Pagination.Create(2, 1, "abc", 5));

		public IAsyncPagedEnumerable<int> WithStrategy(PaginationStrategy strategy) => this;

		public ValueTask DisposeAsync() => ValueTask.CompletedTask;
	}
}
