namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Handlers;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static VerifyXunit.Verifier;

/// <summary>
/// The handler generator compiled against the real Xpandables.Handlers assembly, and its output run: the
/// registrations, the generated mediator's scoping and fallback, and two generating assemblies in one application.
/// </summary>
public sealed class HandlerSourceGeneratorRuntimeTests
{
	private static readonly MetadataReference[] _references = GeneratorHarness.References(
		typeof(IMediator).Assembly,
		typeof(ServiceCollection).Assembly,
		typeof(ServiceProvider).Assembly);

	private const string Application = """
		using System;
		using System.Collections.Generic;
		using System.Handlers;
		using System.Handlers.Generated;
		using System.Linq;
		using System.Runtime.CompilerServices;
		using System.Threading;
		using System.Threading.Tasks;
		using Microsoft.Extensions.DependencyInjection;

		namespace App;

		public sealed class Log
		{
			public List<string> Entries { get; } = [];
		}

		public sealed class Ping : IRequest<bool> { }

		public sealed class PingHandler : IRequestHandler<Ping, bool>
		{
			public ValueTask<bool> HandleAsync(Ping request, CancellationToken cancellationToken = default)
				=> ValueTask.FromResult(RequestScopeAccessor.Current is not null);
		}

		public sealed record Echo(string Text) : IRequest<string>;

		public sealed record EchoHandler : IRequestHandler<Echo, string>
		{
			public ValueTask<string> HandleAsync(Echo request, CancellationToken cancellationToken = default)
				=> ValueTask.FromResult(request.Text);
		}

		public sealed class Numbers : IStreamRequest<int> { }

		public sealed class NumbersHandler : IStreamRequestHandler<Numbers, int>
		{
			public async IAsyncEnumerable<int> HandleAsync(Numbers request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
			{
				for (int i = 0; i < 3; i++)
				{
					await Task.Yield();
					yield return RequestScopeAccessor.Current is null ? -1 : i;
				}
			}
		}

		public sealed class NumbersPreBehavior(Log log) : IPipelinePreBehavior<Numbers>
		{
			public ValueTask HandleAsync(Numbers request, CancellationToken cancellationToken = default)
			{
				log.Entries.Add("pre:numbers");
				return ValueTask.CompletedTask;
			}
		}

		public sealed class Wrapped<T>(T value) : IRequest<T>
		{
			public T Value { get; } = value;
		}

		// Open generic: the generator skips it, so the generated mediator has to fall back to the registered handler.
		public sealed class WrappedHandler<T> : IRequestHandler<Wrapped<T>, T>
		{
			public ValueTask<T> HandleAsync(Wrapped<T> request, CancellationToken cancellationToken = default)
				=> ValueTask.FromResult(request.Value);
		}

		public abstract class AbstractHandler : IRequestHandler<Ping, bool>
		{
			public abstract ValueTask<bool> HandleAsync(Ping request, CancellationToken cancellationToken = default);
		}

		public static class Holder
		{
			// Unreachable from the generated code: skipped rather than emitted as a compile error.
			private sealed class HiddenHandler : IRequestHandler<Ping, bool>
			{
				public ValueTask<bool> HandleAsync(Ping request, CancellationToken cancellationToken = default)
					=> ValueTask.FromResult(false);
			}
		}

		public static class Entry
		{
			public static async Task<string> RunAsync()
			{
				var services = new ServiceCollection();
				services.AddSingleton<Log>();
				services.AddXHandlersGenerated();
				services.AddXRequestHandler<Wrapped<int>, int, WrappedHandler<int>>();
				services.AddMediator();

				using ServiceProvider root = services.BuildServiceProvider();
				using IServiceScope scope = root.CreateScope();
				IMediator mediator = scope.ServiceProvider.GetRequiredService<IMediator>();

				var results = new List<string>
				{
					mediator.GetType().Name,
					"typed:" + await mediator.SendAsync<Ping, bool>(new Ping()),
					"convenience:" + await mediator.SendAsync(new Ping()),
					"record:" + await mediator.SendAsync(new Echo("hi")),
					"fallback:" + await mediator.SendAsync(new Wrapped<int>(42)),
				};

				var items = new List<int>();
				await foreach (int item in mediator.CreateStreamAsync(new Numbers()))
				{
					items.Add(item);
				}

				results.Add("stream:" + string.Join(",", items));
				results.Add(string.Join(",", scope.ServiceProvider.GetRequiredService<Log>().Entries));
				results.Add("handlers:" + services.Count(d => d.ServiceType == typeof(IRequestHandler<Ping, bool>)));

				return string.Join("|", results);
			}
		}
		""";

	[Fact]
	public async Task Generated_Registrations_And_Mediator_Should_Dispatch_Within_The_Request_Scope()
	{
		(GeneratorDriver _, Compilation output) = GeneratorHarness.RunAndCompile(
			new HandlerSourceGenerator(),
			Compile("HandlersApp", Application));

		Assembly assembly = Load(output);
		var run = (Func<Task<string>>)Delegate.CreateDelegate(
			typeof(Func<Task<string>>),
			assembly.GetType("App.Entry", throwOnError: true)!.GetMethod("RunAsync")!);

		string result = await run();

		Assert.Equal(
			"GeneratedMediator_HandlersApp|typed:True|convenience:True|record:hi|fallback:42|stream:0,1,2|pre:numbers|handlers:1",
			result);
	}

	[Fact]
	public void Two_Generating_Assemblies_Should_Not_Collide()
	{
		const string library = """
			using System.Handlers;
			using System.Threading;
			using System.Threading.Tasks;
			using Microsoft.Extensions.DependencyInjection;

			namespace Lib;

			public sealed class LibRequest : IRequest<int> { }

			public sealed class LibHandler : IRequestHandler<LibRequest, int>
			{
				public ValueTask<int> HandleAsync(LibRequest request, CancellationToken cancellationToken = default) => ValueTask.FromResult(1);
			}

			public static class LibRegistration
			{
				public static IServiceCollection AddLib(this IServiceCollection services) =>
					System.Handlers.Generated.ServiceCollectionGeneratedHandlerExtensions_Lib.AddXHandlersGenerated(services);
			}
			""";

		const string app = """
			using System.Handlers;
			using System.Handlers.Generated;
			using System.Threading;
			using System.Threading.Tasks;
			using Lib;
			using Microsoft.Extensions.DependencyInjection;

			namespace App;

			public sealed class AppRequest : IRequest<int> { }

			public sealed class AppHandler : IRequestHandler<AppRequest, int>
			{
				public ValueTask<int> HandleAsync(AppRequest request, CancellationToken cancellationToken = default) => ValueTask.FromResult(2);
			}

			public static class Startup
			{
				public static IServiceCollection Configure(IServiceCollection services) =>
					services.AddLib().AddXHandlersGenerated().AddMediator();
			}
			""";

		(GeneratorDriver _, Compilation libraryOutput) = GeneratorHarness.RunAndCompile(new HandlerSourceGenerator(), Compile("Lib", library));
		MetadataReference libraryReference = MetadataReference.CreateFromImage(Emit(libraryOutput));

		CSharpCompilation appCompilation = GeneratorHarness.Compile([.. _references, libraryReference], app)
			.WithAssemblyName("App");

		GeneratorHarness.RunAndCompile(new HandlerSourceGenerator(), appCompilation);
	}

	[Fact]
	public Task Generated_Sources_Should_Match_The_Snapshot()
	{
		const string source = """
			using System.Collections.Generic;
			using System.Handlers;
			using System.Threading;
			using System.Threading.Tasks;

			namespace App;

			public sealed class Ping : IRequest<bool> { }

			public sealed class PingHandler : IRequestHandler<Ping, bool>
			{
				public ValueTask<bool> HandleAsync(Ping request, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
			}

			public sealed class PingBehavior : IPipelineBehavior<Ping, bool>
			{
				public ValueTask<bool> HandleAsync(Ping request, RequestHandler<bool> nextHandler, CancellationToken cancellationToken) => nextHandler();
			}

			public sealed class Notify : IRequest { }

			public sealed class NotifyHandler : IRequestHandler<Notify>
			{
				public ValueTask HandleAsync(Notify request, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
			}

			public sealed class Numbers : IStreamRequest<int> { }

			public sealed class NumbersHandler : IStreamRequestHandler<Numbers, int>
			{
				public IAsyncEnumerable<int> HandleAsync(Numbers request, CancellationToken cancellationToken = default) => throw null!;
			}

			public sealed class NumbersPre : IPipelinePreBehavior<Numbers>
			{
				public ValueTask HandleAsync(Numbers request, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
			}

			public sealed class Pages : IStreamPagedRequest<int> { }

			public sealed class PagesHandler : IStreamPagedRequestHandler<Pages, int>
			{
				public IAsyncPagedEnumerable<int> HandleAsync(Pages request, CancellationToken cancellationToken = default) => throw null!;
			}
			""";

		(GeneratorDriver driver, _) = GeneratorHarness.RunAndCompile(new HandlerSourceGenerator(), Compile("App", source));

		return Verify(driver).UseDirectory("Snapshots");
	}

	[Fact]
	public void Partial_Handler_Declared_Twice_Should_Be_Registered_Once()
	{
		const string source = """
			using System;
			using System.Handlers;
			using System.Threading;
			using System.Threading.Tasks;

			namespace App;

			public sealed class Ping : IRequest<bool> { }

			public sealed partial class PingHandler : IRequestHandler<Ping, bool>
			{
				public ValueTask<bool> HandleAsync(Ping request, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
			}

			public sealed partial class PingHandler : IDisposable
			{
				public void Dispose() { }
			}
			""";

		(GeneratorDriver driver, _) = GeneratorHarness.RunAndCompile(new HandlerSourceGenerator(), Compile("App", source));
		string output = GeneratorHarness.Generated(driver, "Handlers.GeneratedRegistration.g.cs");

		Assert.Single(output.Split('\n'), static line => line.Contains("AddXRequestHandler<", StringComparison.Ordinal));
	}

	[Fact]
	public void Exception_Handler_Of_A_Stream_Request_Should_Be_Registered()
	{
		const string source = """
			using System;
			using System.Collections.Generic;
			using System.Handlers;
			using System.Threading;
			using System.Threading.Tasks;

			namespace App;

			public sealed class Numbers : IStreamRequest<int> { }

			public sealed class NumbersHandler : IStreamRequestHandler<Numbers, int>
			{
				public IAsyncEnumerable<int> HandleAsync(Numbers request, CancellationToken cancellationToken = default) => throw null!;
			}

			public sealed class NumbersFailure : IRequestHandlerException<Numbers, int>
			{
				public ValueTask<int> HandleAsync(Numbers request, Exception exception, CancellationToken cancellationToken = default) => ValueTask.FromResult(0);
			}
			""";

		(GeneratorDriver driver, _) = GeneratorHarness.RunAndCompile(new HandlerSourceGenerator(), Compile("App", source));

		Assert.Contains(
			"services.AddXRequestHandlerException<global::App.Numbers, int, global::App.NumbersFailure>();",
			GeneratorHarness.Generated(driver, "Handlers.GeneratedRegistration.g.cs"));
	}

	[Fact]
	public void An_Edit_Elsewhere_Should_Leave_The_Model_Cached()
	{
		const string handlers = """
			using System.Handlers;
			using System.Threading;
			using System.Threading.Tasks;

			namespace App;

			public sealed class Ping : IRequest<bool> { }

			public sealed class PingHandler : IRequestHandler<Ping, bool>
			{
				public ValueTask<bool> HandleAsync(Ping request, CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
			}
			""";

		CSharpCompilation first = Compile("App", handlers, "namespace App; public sealed class Other : System.IDisposable { public void Dispose() { } }");
		CSharpCompilation second = first.ReplaceSyntaxTree(
			first.SyntaxTrees.Last(),
			CSharpSyntaxTree.ParseText("namespace App; public sealed class Other : System.IDisposable { public void Dispose() { _ = 1; } }", GeneratorHarness.ParseOptions));

		GeneratorHarness.AssertCached(
			new HandlerSourceGenerator(),
			first,
			second,
			HandlerSourceGenerator.TrackingNames.AssemblyId,
			HandlerSourceGenerator.TrackingNames.Registrations,
			HandlerSourceGenerator.TrackingNames.Model);
	}

	private static CSharpCompilation Compile(string assemblyName, params string[] sources) =>
		GeneratorHarness.Compile(_references, sources).WithAssemblyName(assemblyName);

	private static byte[] Emit(Compilation compilation)
	{
		using var stream = new MemoryStream();
		EmitResult result = compilation.Emit(stream);
		Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
		return stream.ToArray();
	}

	private static Assembly Load(Compilation compilation) => Assembly.Load(Emit(compilation));
}
