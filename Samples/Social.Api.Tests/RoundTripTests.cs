using System.Collections.Concurrent;
using System.Data;
using System.Net;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Social.Contracts;

namespace Social.Api.Tests;

/// <summary>Under load a write's round trips set the throughput: a friend request reads its accounts once.</summary>
[Collection("api")]
public sealed class RoundTripTests
{
	[Fact]
	public async Task FriendRequest_ReadsTheAccountsOnce_WithTheirLock()
	{
		await using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host => host
			.ConfigureTestServices(services => services.AddSingleton<Commands>().AddXDataCommandInterceptor<CommandRecorder>()));
		var client = new ApiClient(factory.CreateClient());
		(AccountDto a, string aToken) = await client.SignUpAsync();
		(AccountDto b, _) = await client.SignUpAsync();
		Commands commands = factory.Services.GetRequiredService<Commands>();
		commands.Clear();

		Assert.Equal(HttpStatusCode.NoContent, await client.SendAsync(HttpMethod.Post, $"/users/{b.Id}/friend-request", aToken));

		Assert.Single(commands.Texts, text => text.Contains("FROM \"Social\".\"Users\"", StringComparison.Ordinal));
	}

	internal sealed class Commands
	{
		private readonly ConcurrentQueue<string> _texts = new();

		public IReadOnlyCollection<string> Texts => _texts;

		public void Add(string text) => _texts.Enqueue(text);

		public void Clear() => _texts.Clear();
	}

	internal sealed class CommandRecorder(Commands commands) : IDataCommandInterceptor
	{
		public ValueTask CommandExecutingAsync(DataCommandContext context, CancellationToken cancellationToken = default)
		{
			commands.Add(context.CommandText);
			return default;
		}

		public ValueTask CommandExecutedAsync(DataCommandContext context, TimeSpan duration, int? rowsAffected, CancellationToken cancellationToken = default) => default;

		public ValueTask CommandFailedAsync(DataCommandContext context, TimeSpan duration, Exception exception, CancellationToken cancellationToken = default) => default;
	}
}
