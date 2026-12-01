using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AspNetCore.AsyncPaged.Tests;

/// <summary>Pagination requests over HTTP (spec D2, D3): signed tokens by default, the limits as options, and 400 for a
/// token or a page size the client got wrong.</summary>
public sealed class PaginationRequestTests
{
	[Fact]
	public void AddXAsyncPaged_RegistersADataProtectionProtector_AndTheLimits()
	{
		using ServiceProvider services = new ServiceCollection()
			.AddXAsyncPaged(limits => limits.MaxPageSize = 200)
			.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider())
			.BuildServiceProvider();

		ICursorTokenProtector protector = services.GetRequiredService<ICursorTokenProtector>();
		string token = ContinuationToken.ForOffset(40).Format(protector);
		PaginationLimits limits = services.GetRequiredService<IOptions<PaginationLimits>>().Value;

		Assert.Equal(40, ContinuationToken.Parse(token, protector).Offset);
		Assert.Throws<CursorTokenException>(() => ContinuationToken.Parse(ContinuationToken.ForOffset(40).Format(), protector));
		Assert.Equal((200, 50), (limits.MaxPageSize, limits.DefaultPageSize));
	}

	[Theory] // limits Pagination.FromRequest would refuse on every request fail when the host starts
	[InlineData(0, 10)]
	[InlineData(10, 0)]
	[InlineData(10, 11)]
	public async Task AddXAsyncPaged_InvalidLimits_FailAtStart(int max, int defaultSize)
	{
		using ServiceProvider services = new ServiceCollection()
			.AddXAsyncPaged(limits => (limits.MaxPageSize, limits.DefaultPageSize) = (max, defaultSize))
			.BuildServiceProvider();

		await Assert.ThrowsAsync<OptionsValidationException>(() => services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync());
		Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<PaginationLimits>>().Value);
	}

	[Fact]
	public void AddXAsyncPaged_KeepsAProtectorTheApplicationRegistered()
	{
		var own = new HmacCursorTokenProtector(new byte[32]);
		using ServiceProvider services = new ServiceCollection()
			.AddSingleton<ICursorTokenProtector>(own)
			.AddXAsyncPaged()
			.BuildServiceProvider();

		Assert.Same(own, services.GetRequiredService<ICursorTokenProtector>());
	}

	public static TheoryData<string> ClientErrors => ["token", "pageSize"];

	[Theory]
	[MemberData(nameof(ClientErrors))]
	public async Task Filter_TokenTheClientGotWrong_Answers400(string error)
	{
		var filter = new AsyncPagedEndpointFilter<int>();
		DefaultHttpContext httpContext = HttpContext();
		EndpointFilterInvocationContext context = EndpointFilterInvocationContext.Create(httpContext, Array.Empty<object>());
		EndpointFilterDelegate next = _ => error == "token"
			? throw new CursorTokenException("bad token")
			: new ValueTask<object?>(Pagination.FromRequest(0, null, new PaginationLimits()));

		object? result = await filter.InvokeAsync(context, next);
		await Assert.IsAssignableFrom<IResult>(result).ExecuteAsync(httpContext);

		Assert.Equal(StatusCodes.Status400BadRequest, httpContext.Response.StatusCode);
		Assert.Equal("application/problem+json; charset=utf-8", httpContext.Response.ContentType);
		using JsonDocument problem = JsonDocument.Parse(Body(httpContext));
		Assert.Equal(400, problem.RootElement.GetProperty("status").GetInt32());
		Assert.Contains(error == "token" ? "bad token" : "page size", problem.RootElement.GetProperty("detail").GetString(), StringComparison.Ordinal);
	}

	[Fact]
	public async Task Filter_ResponseAlreadyStarted_RethrowsTheTokenFailure()
	{
		var filter = new AsyncPagedEndpointFilter<int>();
		DefaultHttpContext httpContext = HttpContext();
		httpContext.Features.Set<IHttpResponseFeature>(new StartedResponseFeature());
		EndpointFilterInvocationContext context = EndpointFilterInvocationContext.Create(httpContext, Array.Empty<object>());

		await Assert.ThrowsAsync<CursorTokenException>(async () =>
			await filter.InvokeAsync(context, _ => throw new CursorTokenException("bad token")));
	}

	[Fact] // a deferred sequence reads the client's token only when the result runs: still a 400, not rethrown
	public async Task Result_DeferredTokenFailure_Answers400()
	{
		IAsyncPagedEnumerable<int> deferred = AsyncPagedEnumerable.Create<int>(
			(Func<CancellationToken, ValueTask<IAsyncPagedEnumerable<int>>>)(_ => throw new CursorTokenException("bad token")));
		DefaultHttpContext httpContext = HttpContext();

		await new AsyncPagedResult<int>(deferred, new TestJsonContext()).ExecuteAsync(httpContext);

		Assert.Equal(StatusCodes.Status400BadRequest, httpContext.Response.StatusCode);
		Assert.Contains("bad token", Body(httpContext), StringComparison.Ordinal);
	}

	[Fact] // H1: the serialized item reached the body writer before the first flush, so the answer was a 500 over part of the page
	public async Task Result_TokenFailureAfterAnItemWasSerialized_BeforeTheFirstFlush_Answers400WithTheProblemAlone()
	{
		IAsyncPagedEnumerable<int> source = AsyncPagedEnumerable.Create(FailsAfterOneItem());
		DefaultHttpContext httpContext = HttpContext();

		await new AsyncPagedResult<int>(source, new TestJsonContext()).ExecuteAsync(httpContext);

		Assert.Equal(StatusCodes.Status400BadRequest, httpContext.Response.StatusCode);
		using JsonDocument problem = JsonDocument.Parse(Body(httpContext));
		Assert.Equal(400, problem.RootElement.GetProperty("status").GetInt32());
		Assert.Contains("bad token", problem.RootElement.GetProperty("detail").GetString(), StringComparison.Ordinal);

		static async IAsyncEnumerable<int> FailsAfterOneItem()
		{
			yield return 1;
			await Task.CompletedTask;
			throw new CursorTokenException("bad token");
		}
	}

	private sealed class StartedResponseFeature : HttpResponseFeature
	{
		public override bool HasStarted => true;
	}

	private static DefaultHttpContext HttpContext()
	{
		DefaultHttpContext httpContext = new() { RequestServices = new ServiceCollection().BuildServiceProvider() };
		httpContext.Response.Body = new MemoryStream();
		return httpContext;
	}

	private static string Body(HttpContext httpContext) =>
		Encoding.UTF8.GetString(((MemoryStream)httpContext.Response.Body).ToArray());
}
