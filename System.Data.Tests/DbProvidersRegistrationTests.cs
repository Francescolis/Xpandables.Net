using System.Diagnostics.CodeAnalysis;
using System.Reflection;

using Microsoft.Data.Sqlite;

namespace System.Data.Tests;

/// <summary>C-M4: registering a provider is race-free, and the lookup says when its result is not null.</summary>
public sealed class DbProvidersRegistrationTests
{
	[Fact]
	public void RegisterIfNotExists_IsRaceFree()
	{
		const int Threads = 32;
		int racedNames = 0;

		for (int round = 0; round < 50; round++)
		{
			string name = $"Race.Provider.{Guid.NewGuid():N}";
			using var barrier = new Barrier(Threads);
			int registered = 0;
			Thread[] threads = [.. Enumerable.Range(0, Threads).Select(_ => new Thread(() =>
			{
				barrier.SignalAndWait();
				if (DbProviders.RegisterIfNotExists(name, SqliteFactory.Instance))
				{
					Interlocked.Increment(ref registered);
				}
			}))];

			foreach (Thread thread in threads)
			{
				thread.Start();
			}

			foreach (Thread thread in threads)
			{
				thread.Join();
			}

			if (registered != 1)
			{
				racedNames++;
			}
		}

		Assert.Equal(0, racedNames);
	}

	[Fact]
	public void TryGetFactory_AnnotatesNotNullWhen()
	{
		ParameterInfo factory = typeof(DbProviders).GetMethod(nameof(DbProviders.TryGetFactory))!.GetParameters()[1];

		Assert.True(factory.GetCustomAttribute<NotNullWhenAttribute>()?.ReturnValue);
	}
}
