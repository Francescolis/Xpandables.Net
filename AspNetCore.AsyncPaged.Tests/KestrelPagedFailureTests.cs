using System.Net.Sockets;
using System.Text;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AspNetCore.AsyncPaged.Tests;

/// <summary>
/// A paged response that fails on a real Kestrel, read as raw HTTP: before the first flush the answer is a clean 500 (no part
/// of the page, also for a page past the 4 KB a plain IAsyncEnumerable endpoint already sends under its 500); after it the
/// connection is aborted, never a truncated page that looks complete.
/// </summary>
public sealed class KestrelPagedFailureTests
{
	public sealed record Item(int Id, string Name);

	private static async IAsyncEnumerable<Item> FailsAfter(int count)
	{
		for (int i = 0; i < count; i++)
		{
			yield return new Item(i, "item-" + new string('x', 30));
		}

		await Task.CompletedTask;
		throw new InvalidOperationException("boom");
	}

	[Theory]
	[InlineData(1, false)]
	[InlineData(200, false)] // about 10 KB: past a pipe segment, before the 16 KB flush
	[InlineData(1, true)]
	[InlineData(200, true)]
	public async Task FailureBeforeTheFirstFlush_IsACleanError(int items, bool resultMiddleware)
	{
		await using WebApplication app = await StartAsync(items, resultMiddleware);

		string raw = await RawGetAsync(app, "/fail");

		Assert.StartsWith("HTTP/1.1 500", raw, StringComparison.Ordinal);
		Assert.DoesNotContain("item-", raw, StringComparison.Ordinal);
		Assert.DoesNotContain("\"pagination\"", raw, StringComparison.Ordinal);
	}

	[Fact] // about 40 KB: flushed before the failure, the connection is aborted (its reset may drop what the client had not
	// read yet): never a page that ends, never a 500 after the 200
	public async Task FailureAfterTheFirstFlush_AbortsTheConnection()
	{
		await using WebApplication app = await StartAsync(800, resultMiddleware: false);

		string raw = await RawGetAsync(app, "/fail");

		Assert.True(raw.Length == 0 || raw.StartsWith("HTTP/1.1 200", StringComparison.Ordinal), raw[..Math.Min(raw.Length, 200)]);
		Assert.DoesNotContain("]}", raw, StringComparison.Ordinal);
		Assert.DoesNotContain("HTTP/1.1 500", raw, StringComparison.Ordinal);
	}

	private static async Task<WebApplication> StartAsync(int items, bool resultMiddleware)
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
		builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
		builder.Logging.ClearProviders();
		if (resultMiddleware)
		{
			builder.Services.AddXResultMiddleware();
		}

		WebApplication app = builder.Build();
		if (resultMiddleware)
		{
			app.UseXResultMiddleware();
		}

		app.MapGet("/fail", () => new AsyncPagedResult<Item>(
			FailsAfter(items).ToAsyncPagedEnumerable(Pagination.Create(10, 1, null, items + 1)), new TestJsonContext()));
		await app.StartAsync();
		return app;
	}

	private static async Task<string> RawGetAsync(WebApplication app, string path)
	{
		var uri = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
		using var client = new TcpClient();
		await client.ConnectAsync(uri.Host, uri.Port);
		await using NetworkStream stream = client.GetStream();
		await stream.WriteAsync(Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: {uri.Authority}\r\nConnection: close\r\n\r\n"));
		using var response = new MemoryStream();
		try
		{
			await stream.CopyToAsync(response).WaitAsync(TimeSpan.FromSeconds(10));
		}
		catch (IOException)
		{
			// An aborted connection ends the read with a reset: what arrived before it is the answer.
		}

		return Encoding.UTF8.GetString(response.ToArray());
	}
}
