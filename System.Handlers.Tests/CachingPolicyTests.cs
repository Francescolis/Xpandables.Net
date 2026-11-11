using System.Results;

using Microsoft.Extensions.Caching.Memory;

namespace System.Handlers.Tests;

public sealed class CachingPolicyTests : IDisposable
{
	private readonly MemoryCache _cache = new(new MemoryCacheOptions());

	public void Dispose() => _cache.Dispose();

	[Fact]
	public async Task Keys_ArePrefixedByRequestType()
	{
		string first = await new CachingBehavior<KeyedA, string>(new RequestCache(_cache))
			.HandleAsync(new KeyedA(), () => ValueTask.FromResult("A"));
		string second = await new CachingBehavior<KeyedB, string>(new RequestCache(_cache))
			.HandleAsync(new KeyedB(), () => ValueTask.FromResult("B"));

		Assert.Equal("A", first);
		Assert.Equal("B", second);
	}

	[Fact]
	public async Task SizeLimitedCache_DoesNotThrow()
	{
		using var cache = new MemoryCache(new MemoryCacheOptions { SizeLimit = 10 });
		var behavior = new CachingBehavior<KeyedA, string>(new RequestCache(cache));
		int calls = 0;

		_ = await behavior.HandleAsync(new KeyedA(), () => ValueTask.FromResult($"call {++calls}"));
		string second = await behavior.HandleAsync(new KeyedA(), () => ValueTask.FromResult($"call {++calls}"));

		Assert.Equal("call 1", second);
		Assert.Equal(1, calls);
	}

	[Fact]
	public async Task NullResponse_IsCachedAndServed()
	{
		var behavior = new CachingBehavior<NullableQuery, string?>(new RequestCache(_cache));
		int calls = 0;

		_ = await behavior.HandleAsync(new NullableQuery(), () => { calls++; return ValueTask.FromResult<string?>(null); });
		string? second = await behavior.HandleAsync(new NullableQuery(), () => { calls++; return ValueTask.FromResult<string?>("late"); });

		Assert.Null(second);
		Assert.Equal(1, calls);
	}

	[Fact]
	public async Task FailedResult_IsNotCachedByDefault()
	{
		var behavior = new CachingBehavior<ResultQuery, Result>(new RequestCache(_cache));
		int calls = 0;

		_ = await behavior.HandleAsync(new ResultQuery(), () => { calls++; return ValueTask.FromResult(Result.Failure()); });
		Result second = await behavior.HandleAsync(new ResultQuery(), () => { calls++; return ValueTask.FromResult(Result.Success()); });
		Result third = await behavior.HandleAsync(new ResultQuery(), () => { calls++; return ValueTask.FromResult(Result.Failure()); });

		Assert.Equal(2, calls);
		Assert.True(second.IsSuccess);
		Assert.True(third.IsSuccess);
	}

	[Fact]
	public async Task RedirectResult_IsNotCached()
	{
		var behavior = new CachingBehavior<ResultQuery, Result>(new RequestCache(_cache));
		int calls = 0;

		_ = await behavior.HandleAsync(new ResultQuery(), () => { calls++; return ValueTask.FromResult(Result.Success(System.Net.HttpStatusCode.Found)); });
		Result second = await behavior.HandleAsync(new ResultQuery(), () => { calls++; return ValueTask.FromResult(Result.Success()); });
		Result third = await behavior.HandleAsync(new ResultQuery(), () => { calls++; return ValueTask.FromResult(Result.Failure()); });

		Assert.Equal(2, calls);
		Assert.True(second.IsSuccess);
		Assert.True(third.IsSuccess);
	}

	[Fact]
	public async Task ShouldCacheOverride_IsHonoured()
	{
		var behavior = new CachingBehavior<NeverCachedQuery, string>(new RequestCache(_cache));
		int calls = 0;

		_ = await behavior.HandleAsync(new NeverCachedQuery(), () => ValueTask.FromResult($"call {++calls}"));
		string second = await behavior.HandleAsync(new NeverCachedQuery(), () => ValueTask.FromResult($"call {++calls}"));

		Assert.Equal("call 2", second);
	}

	[Fact]
	public async Task VoidRequest_RepeatedWithinWindow_IsSkipped()
	{
		var behavior = new CachingBehavior<CachedCommand>(new RequestCache(_cache));
		int calls = 0;

		await behavior.HandleAsync(new CachedCommand(), () => { calls++; return ValueTask.CompletedTask; });
		await behavior.HandleAsync(new CachedCommand(), () => { calls++; return ValueTask.CompletedTask; });

		Assert.Equal(1, calls);
	}
}

public sealed record KeyedA : IRequest<string>, ICacheableRequest
{
	public string CacheKey => "same";
}

public sealed record KeyedB : IRequest<string>, ICacheableRequest
{
	public string CacheKey => "same";
}

public sealed record NullableQuery : IRequest<string?>, ICacheableRequest
{
	public string CacheKey => "nullable";
}

public sealed record ResultQuery : IRequest<Result>, ICacheableRequest
{
	public string CacheKey => "result";
}

public sealed record NeverCachedQuery : IRequest<string>, ICacheableRequest
{
	public string CacheKey => "never";

	public bool ShouldCache(object? response) => false;
}

public sealed record CachedCommand : IRequest, ICacheableRequest
{
	public string CacheKey => "command";
}
