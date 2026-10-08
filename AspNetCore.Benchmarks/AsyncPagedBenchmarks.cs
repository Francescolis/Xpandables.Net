using System.Runtime.CompilerServices;

using BenchmarkDotNet.Attributes;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace AspNetCore.Benchmarks;

/// <summary>
/// Minimal API endpoints streaming a sequence as JSON: an <see cref="IAsyncEnumerable{T}"/> written by ASP.NET Core alone
/// (a root array), against an <see cref="IAsyncPagedEnumerable{T}"/> written by AspNetCore.AsyncPaged
/// (<c>{"pagination":…,"items":[…]}</c>) through the endpoint filter and through <see cref="AsyncPagedResult{TResult}"/>.
/// The same items, a source that completes synchronously; the setup sends each request once and checks the answers.
/// </summary>
[MemoryDiagnoser]
public class AsyncPagedBenchmarks
{
	private WebPipeline _native = null!;
	private WebPipeline _library = null!;

	[Params(10, 1_000)]
	public int Count { get; set; }

	[GlobalSetup]
	public async Task SetupAsync()
	{
		User[] users = [.. Enumerable.Range(1, Count).Select(Users.Get)];

		_native = WebPipeline.Create(
			static services => services.ConfigureHttpJsonOptions(static options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, BenchJsonContext.Default)),
			app => app.MapGet("/users", () => Stream(users)));

		_library = WebPipeline.Create(
			static services => services.AddXJsonSerializerOptions(static options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, BenchJsonContext.Default)),
			app =>
			{
				_ = app.MapGet("/users", () => Stream(users).ToAsyncPagedEnumerable(users.Length)).WithXAsyncPagedSupport<User>();
				_ = app.MapGet("/users/result", ([FromServices] IJsonSerializerContext context) =>
					Stream(users).ToAsyncPagedEnumerable(users.Length).ToResult(context));
			});

		string native = await _native.DescribeAsync("GET", "/users").ConfigureAwait(false);
		foreach (string path in (string[])["/users", "/users/result"])
		{
			string library = await _library.DescribeAsync("GET", path).ConfigureAwait(false);
			Console.WriteLine($"// GET {path}\n//   native:  {Head(native)}\n//   library: {Head(library)}");
			Comparison.Check($"GET {path}", native, library, sameBody: false);
			if (!library.Contains($"\"totalCount\":{Count}", StringComparison.Ordinal)
				|| !library.Contains(native[(native.IndexOf(" body=", StringComparison.Ordinal) + 6)..], StringComparison.Ordinal))
			{
				throw new InvalidOperationException($"GET {path}: not the same items with their pagination:\n  native:  {Head(native)}\n  library: {Head(library)}");
			}
		}

		static string Head(string described) => described.Length > 200 ? described[..200] + "…" : described;
	}

	[GlobalCleanup]
	public async Task CleanupAsync()
	{
		await _native.DisposeAsync().ConfigureAwait(false);
		await _library.DisposeAsync().ConfigureAwait(false);
	}

	[Benchmark(Baseline = true)]
	public Task<int> NativeAsyncEnumerable() => _native.SendAsync("GET", "/users");

	[Benchmark]
	public Task<int> LibraryEndpointFilter() => _library.SendAsync("GET", "/users");

	[Benchmark]
	public Task<int> LibraryResult() => _library.SendAsync("GET", "/users/result");

	private static async IAsyncEnumerable<User> Stream(User[] users, [EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		foreach (User user in users)
		{
			cancellationToken.ThrowIfCancellationRequested();
			yield return user;
		}

		await Task.CompletedTask.ConfigureAwait(false);
	}
}
