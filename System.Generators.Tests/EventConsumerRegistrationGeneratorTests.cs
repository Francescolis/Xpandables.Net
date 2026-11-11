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
namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Events;
using System.IO;
using System.Linq;
using System.Reflection;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

public sealed class EventConsumerRegistrationGeneratorTests
{
	private const string Usings = """
		using System;
		using System.Events;
		using System.Events.DomainEvents;
		using System.Events.IntegrationEvents;
		using System.Threading;
		using System.Threading.Tasks;

		""";

	private const string Shapes = Usings + """
		namespace Shop;

		public sealed record Paid : IntegrationEvent;
		public sealed record Placed : DomainEvent;

		public sealed class PaidConsumer : IEventConsumer<Paid>
		{
			public Task ConsumeAsync(Paid @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
		}

		public sealed class Billing : IEventConsumer<Paid>, IEventConsumer<Placed>, IInboxConsumer
		{
			public string Consumer => "billing";
			public Task ConsumeAsync(Paid @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			public Task ConsumeAsync(Placed @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
		}
		""";

	[Fact]
	public void ClosedConsumers_OneRegistrationPerInterface_AndCompile()
	{
		GeneratorRun run = Run(Shapes, "Shop.Orders");

		Assert.Empty(run.Errors);
		Assert.Empty(run.Warnings);
		Assert.Equal("ShopOrdersEventConsumerRegistrations.g.cs", run.HintName);
		Assert.Contains("AddXIntegrationEventConsumer<global::Shop.Paid, global::Shop.PaidConsumer>(services)", run.Output);
		Assert.Contains("AddXEventConsumer<global::Shop.Placed, global::Shop.Billing>(services, null)", run.Output);
	}

	[Fact] // G6: every consumer of an integration event goes through the inbox; a domain event's does not
	public void IntegrationEventConsumers_GoThroughTheInbox_DomainOnesDoNot()
	{
		GeneratorRun run = Run(Shapes, "Shop.Orders");

		Assert.Contains("AddXIntegrationEventConsumer<global::Shop.Paid, global::Shop.Billing>(services)", run.Output);
		Assert.Contains("AddXIntegrationEventConsumer<global::Shop.Paid, global::Shop.PaidConsumer>(services)", run.Output);
		Assert.Contains("AddXEventConsumer<global::Shop.Placed, global::Shop.Billing>(services, null)", run.Output);
		Assert.DoesNotContain("AddXEventConsumer<global::Shop.Paid", run.Output);
	}

	[Fact] // a consumer of the integration event contract itself goes through the inbox too
	public void ConsumerOfIIntegrationEvent_GoesThroughTheInbox()
	{
		GeneratorRun run = Run(Shapes + """

			public sealed class Forwarder : IEventConsumer<IIntegrationEvent>
			{
				public Task ConsumeAsync(IIntegrationEvent @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""", "Shop.Orders");

		Assert.Empty(run.Errors);
		Assert.Contains("AddXIntegrationEventConsumer<global::System.Events.IntegrationEvents.IIntegrationEvent, global::Shop.Forwarder>(services)", run.Output);
		Assert.DoesNotContain("AddXEventConsumer<global::System.Events.IntegrationEvents.IIntegrationEvent", run.Output);
	}

	[Fact]
	public void OpenConsumer_IsClosedOverTheMatchingEvents()
	{
		GeneratorRun run = Run(Shapes + """

			public sealed class Audit<TEvent> : IEventConsumer<TEvent> where TEvent : class, IIntegrationEvent
			{
				public Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""", "Shop.Orders");

		Assert.Empty(run.Errors);
		Assert.Contains("AddXIntegrationEventConsumer<global::Shop.Paid, global::Shop.Audit<global::Shop.Paid>>(services)", run.Output);
		Assert.DoesNotContain("Audit<global::Shop.Placed>", run.Output);
	}

	[Fact]
	public void OpenConsumer_MatchingNothing_ReportsXEC002()
	{
		GeneratorRun run = Run(Shapes + """

			public interface ITenantEvent : IEvent;
			public sealed class Tenancy<TEvent> : IEventConsumer<TEvent> where TEvent : class, ITenantEvent
			{
				public Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""", "Shop.Orders");

		Assert.Contains(run.Result.Diagnostics, diagnostic => diagnostic.Id == "XEC002");
		Assert.DoesNotContain("Tenancy", run.Output);
	}

	[Fact]
	public void InaccessibleConsumer_ReportsXEC001()
	{
		GeneratorRun run = Run(Shapes + """

			public static class Holder
			{
				private sealed class Hidden : IEventConsumer<Paid>
				{
					public Task ConsumeAsync(Paid @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
				}
			}
			""", "Shop.Orders");

		Assert.Contains(run.Result.Diagnostics, diagnostic => diagnostic.Id == "XEC001");
		// A #pragma warning disable suppresses a generator warning only when its location is in a syntax tree of the compilation.
		Assert.All(run.Result.Diagnostics.Where(diagnostic => diagnostic.Id == "XEC001"),
			diagnostic => Assert.Contains(diagnostic.Location.SourceTree, run.Compilation.SyntaxTrees));
		Assert.DoesNotContain("Hidden", run.Output);
	}

	[Fact]
	public void FileLocalOrGenericNestedConsumers_ReportXEC001_AndTheOutputCompiles()
	{
		GeneratorRun run = Run(Shapes + """

			file sealed class FileConsumer : IEventConsumer<Paid>
			{
				public Task ConsumeAsync(Paid @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}

			public static class Outer<T>
			{
				public sealed class Inner : IEventConsumer<Paid>
				{
					public Task ConsumeAsync(Paid @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
				}
			}
			""", "Shop.Orders");

		Assert.Empty(run.Errors);
		Assert.Equal(2, run.Result.Diagnostics.Count(diagnostic => diagnostic.Id == "XEC001"));
		Assert.DoesNotContain("FileConsumer", run.Output);
		Assert.DoesNotContain("Inner", run.Output);
	}

	[Fact]
	public void FileLocalEvent_DoesNotCloseAnOpenConsumer()
	{
		GeneratorRun run = Run(Shapes + """

			file sealed record Hidden : IntegrationEvent;

			public sealed class Audit<TEvent> : IEventConsumer<TEvent> where TEvent : class, IIntegrationEvent
			{
				public Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""", "Shop.Orders");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain("Hidden", run.Output);
	}

	[Fact] // a constraint mentioning the event (IEquatable<TEvent>) is matched
	public void OpenConsumer_ConstraintMentioningTheEvent_IsClosed()
	{
		GeneratorRun run = Run(Shapes + """

			public sealed class Dedup<TEvent> : IEventConsumer<TEvent> where TEvent : class, IEvent, IEquatable<TEvent>
			{
				public Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""", "Shop.Orders");

		Assert.Empty(run.Errors);
		Assert.Contains("AddXIntegrationEventConsumer<global::Shop.Paid, global::Shop.Dedup<global::Shop.Paid>>(services)", run.Output);
		Assert.Contains("AddXEventConsumer<global::Shop.Placed, global::Shop.Dedup<global::Shop.Placed>>(services, null)", run.Output);
	}

	[Fact] // new() over an event with required members does not compile (CS9040)
	public void OpenConsumer_NewConstraint_SkipsAnEventWithRequiredMembers()
	{
		GeneratorRun run = Run(Shapes + """

			public sealed record Tagged : IntegrationEvent { public required string Tag { get; init; } }

			public sealed record Stamped : IntegrationEvent
			{
				[System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
				public Stamped() => Stamp = "now";

				public required string Stamp { get; init; }
			}

			public sealed class Fresh<TEvent> : IEventConsumer<TEvent> where TEvent : class, IIntegrationEvent, new()
			{
				public Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""", "Shop.Orders");

		Assert.Empty(run.Errors);
		Assert.Contains("global::Shop.Fresh<global::Shop.Paid>", run.Output);
		Assert.Contains("global::Shop.Fresh<global::Shop.Stamped>", run.Output);
		Assert.DoesNotContain("global::Shop.Fresh<global::Shop.Tagged>", run.Output);
	}

	[Fact] // the step is tracked, so its caching is checked
	public void UnrelatedEdit_KeepsOutputCached()
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"Shop.Orders",
			[CSharpSyntaxTree.ParseText(Shapes)],
			GetReferences(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			[new EventConsumerRegistrationGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
		driver = driver.RunGenerators(compilation);

		GeneratorRunResult result = driver
			.RunGenerators(compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("namespace Other { public sealed class Unrelated { } }")))
			.GetRunResult().Results[0];

		IncrementalGeneratorRunStep[] steps = [.. result.TrackedSteps["EventConsumerTypes"], .. result.TrackedOutputSteps.SelectMany(step => step.Value)];
		Assert.NotEmpty(steps);
		Assert.All(
			steps.SelectMany(step => step.Outputs),
			output => Assert.True(
				output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
				$"step output was {output.Reason}"));
	}

	[Fact] // My.App and MyApp both generate MyAppEventConsumerRegistrations
	public void ReferencedAssemblyWithTheSameIdentifier_ReportsXGN001()
	{
		MetadataReference library = Run(Shapes, "Shop.Orders").Reference;

		GeneratorRun app = Run(Usings + """
			namespace App;
			public sealed record Shipped : IntegrationEvent;
			public sealed class ShippedConsumer : IEventConsumer<Shipped>
			{
				public Task ConsumeAsync(Shipped @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""", "ShopOrders", library);

		Diagnostic collision = Assert.Single(app.Result.Diagnostics, diagnostic => diagnostic.Id == "XGN001");
		Assert.Equal(DiagnosticSeverity.Warning, collision.Severity);
		Assert.Contains("Shop.Orders", collision.GetMessage(), StringComparison.Ordinal);
		Assert.Contains("ShopOrdersEventConsumerRegistrations", collision.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // [Obsolete]/[Experimental] events and consumers: the registration disables their ids
	public void ObsoleteAndExperimentalTypes_AreRegisteredWithTheirIdsSuppressed()
	{
		GeneratorRun run = Run(Usings + """
			namespace Legacy;

			[Obsolete("v2")]
			public sealed record Moved : IntegrationEvent;

			[Obsolete("v2", DiagnosticId = "XPOBS20")]
			public sealed class MovedConsumer : IEventConsumer<Moved>
			{
				public Task ConsumeAsync(Moved @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}

			public sealed record Fresh : IntegrationEvent;

			[System.Diagnostics.CodeAnalysis.Experimental("XPEXP20")]
			public sealed class PreviewConsumer : IEventConsumer<Fresh>
			{
				public Task ConsumeAsync(Fresh @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}

			public sealed class Audit<TEvent> : IEventConsumer<TEvent> where TEvent : class, IIntegrationEvent
			{
				public Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""", "Legacy");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain(run.Diagnostics, diagnostic =>
			diagnostic.Severity >= DiagnosticSeverity.Warning
			&& diagnostic.Location.SourceTree is { } tree
			&& run.Result.GeneratedTrees.Contains(tree));
		Assert.Contains("global::Legacy.MovedConsumer", run.Output);
		Assert.Contains("global::Legacy.PreviewConsumer", run.Output);
		Assert.Contains("global::Legacy.Audit<global::Legacy.Moved>", run.Output);
	}

	[Fact] // CS0619 cannot be suppressed, and XEC001 says why a consumer is skipped
	public void ErrorFormObsoleteOrGenericNestedConsumer_ReportsXEC001WithTheReason()
	{
		GeneratorRun run = Run(Shapes + """

			[Obsolete("gone", true)]
			public sealed class GoneConsumer : IEventConsumer<Paid>
			{
				public Task ConsumeAsync(Paid @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}

			public sealed class Outer<T>
			{
				public sealed class NestedConsumer : IEventConsumer<Paid>
				{
					public Task ConsumeAsync(Paid @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
				}
			}
			""", "Shop.Orders");

		Assert.Empty(run.Errors);
		string[] messages = [.. run.Result.Diagnostics.Where(diagnostic => diagnostic.Id == "XEC001").Select(diagnostic => diagnostic.GetMessage()).Order()];
		Assert.Equal(2, messages.Length);
		Assert.Contains(messages, message => message.Contains("GoneConsumer", StringComparison.Ordinal) && message.Contains("[Obsolete] as an error", StringComparison.Ordinal));
		Assert.Contains(messages, message => message.Contains("NestedConsumer", StringComparison.Ordinal) && message.Contains("generic type", StringComparison.Ordinal));
		Assert.DoesNotContain("GoneConsumer", run.Output);
	}

	[Fact] // a constraint mentioning the event inside an array or a nested interface
	public void OpenConsumer_ArrayAndNestedConstraints_AreClosed()
	{
		GeneratorRun run = Run(Usings + """
			namespace Boxes;

			public interface IBox<T> { }
			public static class Holder { public interface IMark<T> { } }

			public sealed record Packed : IntegrationEvent, IBox<Packed[]>, Holder.IMark<Packed>;

			public sealed class ArrayBox<TEvent> : IEventConsumer<TEvent> where TEvent : class, IEvent, IBox<TEvent[]>
			{
				public Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}

			public sealed class Marked<TEvent> : IEventConsumer<TEvent> where TEvent : class, IEvent, Holder.IMark<TEvent>
			{
				public Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""", "Boxes");

		Assert.Empty(run.Errors);
		Assert.Contains("global::Boxes.ArrayBox<global::Boxes.Packed>", run.Output);
		Assert.Contains("global::Boxes.Marked<global::Boxes.Packed>", run.Output);
		Assert.DoesNotContain(run.Result.Diagnostics, diagnostic => diagnostic.Id == "XEC002");
	}

	[Fact] // no XGN001 when the identifiers differ, when this assembly emits nothing, or through an extern alias
	public void DistinctIdentifiersOrNothingEmitted_ReportNoXGN001()
	{
		MetadataReference library = Run(Shapes, "Shop.Orders").Reference;

		GeneratorRun other = Run(Usings + """
			namespace App;
			public sealed record Shipped : IntegrationEvent;
			public sealed class ShippedConsumer : IEventConsumer<Shipped>
			{
				public Task ConsumeAsync(Shipped @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""", "App", library);
		GeneratorRun empty = Run(Usings + "namespace Quiet; public sealed record Nothing : IntegrationEvent;", "ShopOrders", library);
		GeneratorRun aliased = Run(Usings + """
			namespace Aliased;
			public sealed record Shipped : IntegrationEvent;
			public sealed class ShippedConsumer : IEventConsumer<Shipped>
			{
				public Task ConsumeAsync(Shipped @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""", "ShopOrders", library.WithAliases(["lib"]));

		Assert.DoesNotContain(other.Result.Diagnostics, diagnostic => diagnostic.Id == "XGN001");
		Assert.DoesNotContain(empty.Result.Diagnostics, diagnostic => diagnostic.Id == "XGN001");
		Assert.DoesNotContain(aliased.Result.Diagnostics, diagnostic => diagnostic.Id == "XGN001");
	}

	[Fact]
	public void TwoAssemblies_GetTheirOwnRegistration()
	{
		MetadataReference library = Run(Shapes, "Shop.Billing").Reference;
		GeneratorRun app = Run(Usings + """
			namespace App;
			public sealed record Shipped : IntegrationEvent;
			public sealed class ShippedConsumer : IEventConsumer<Shipped>
			{
				public Task ConsumeAsync(Shipped @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			public static class Startup
			{
				public static void Configure(Microsoft.Extensions.DependencyInjection.IServiceCollection services)
				{
					System.Events.Generated.ShopBillingEventConsumerRegistrations.AddXShopBillingEventConsumers(services);
					System.Events.Generated.AppEventConsumerRegistrations.AddXAppEventConsumers(services);
				}
			}
			""", "App", library);

		Assert.Empty(app.Errors);
	}

	[Fact]
	public void WithoutTheContracts_GeneratesNothing()
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"NoEvents",
			[CSharpSyntaxTree.ParseText("namespace Other { public interface IEventConsumer<T> { } public sealed class C : IEventConsumer<int> { } }")],
			[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

		GeneratorRunResult result = CSharpGeneratorDriver.Create(new EventConsumerRegistrationGenerator())
			.RunGenerators(compilation).GetRunResult().Results[0];

		Assert.Empty(result.GeneratedSources);
		Assert.Empty(result.Diagnostics);
	}

	[Fact]
	public void ContractsAssembly_GetsNothing()
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"Contracts",
			[CSharpSyntaxTree.ParseText("""
				using System.Threading;
				using System.Threading.Tasks;
				namespace System.Events
				{
					public interface IEvent { }
					public interface IEventConsumer<in TEvent> where TEvent : class, IEvent
					{
						Task ConsumeAsync(TEvent @event, CancellationToken cancellationToken = default);
					}
					public sealed class Ping : IEvent { }
					public sealed class PingConsumer : IEventConsumer<Ping>
					{
						public Task ConsumeAsync(Ping @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
					}
				}
				""")],
			[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

		GeneratorRunResult result = CSharpGeneratorDriver.Create(new EventConsumerRegistrationGenerator())
			.RunGenerators(compilation).GetRunResult().Results[0];

		Assert.Empty(result.GeneratedSources);
		Assert.Empty(result.Diagnostics);
	}

	[Fact] // a consumer of an event type generated code cannot reference is not registered: XEC001, not CS0122
	public void ConsumerOfAnInaccessibleEvent_ReportsXEC001_AndTheOutputCompiles()
	{
		GeneratorRun run = Run(Shapes + """

			public class Outer
			{
				private sealed record Secret : IntegrationEvent;

				internal sealed class SecretConsumer : IEventConsumer<Secret>
				{
					Task IEventConsumer<Secret>.ConsumeAsync(Secret @event, CancellationToken cancellationToken) => Task.CompletedTask;
				}
			}
			""", "Shop.Orders");

		Assert.Empty(run.Errors);
		Assert.Contains(run.Result.Diagnostics, diagnostic => diagnostic.Id == "XEC001" && diagnostic.GetMessage().Contains("event type", StringComparison.Ordinal));
		Assert.DoesNotContain("SecretConsumer", run.Output);
	}

	private sealed record GeneratorRun(Compilation Compilation, GeneratorDriverRunResult Result)
	{
		public string Output => Result.GeneratedTrees.Single().GetText().ToString();

		public string HintName => Result.Results.Single().GeneratedSources.Single().HintName;

		public IReadOnlyList<Diagnostic> Diagnostics =>
			[.. Result.Diagnostics, .. Compilation.GetDiagnostics()];

		public IReadOnlyList<Diagnostic> Errors =>
			[.. Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];

		public IReadOnlyList<Diagnostic> Warnings =>
			[.. Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning)];

		public MetadataReference Reference => Compilation.ToMetadataReference();
	}

	[Fact]
	public void ExcludedConsumer_IsNotRegistered()
	{
		GeneratorRun run = Run(Shapes + """

			public sealed class ExcludeFromRegistrationAttribute : System.Attribute;

			[ExcludeFromRegistration]
			public sealed class Excluded : IEventConsumer<Paid>
			{
				public Task ConsumeAsync(Paid @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
			}
			""", "Shop.Orders");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain("global::Shop.Excluded", run.Output);
		Assert.Contains("global::Shop.PaidConsumer", run.Output);
	}

	private static GeneratorRun Run(string source, string assemblyName, params MetadataReference[] references)
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			assemblyName,
			[CSharpSyntaxTree.ParseText(source)],
			[.. GetReferences(), .. references],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new EventConsumerRegistrationGenerator())
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
		return new GeneratorRun(output, driver.GetRunResult());
	}

	private static MetadataReference[] GetReferences()
	{
		var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var refs = new List<MetadataReference>();

		void Add(string? path)
		{
			if (!string.IsNullOrEmpty(path) && paths.Add(path))
			{
				refs.Add(MetadataReference.CreateFromFile(path));
			}
		}

		Add(typeof(object).Assembly.Location);
		Add(typeof(IServiceCollection).Assembly.Location);
		Add(typeof(ServiceCollection).Assembly.Location);
		Add(typeof(IEvent).Assembly.Location);

		foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
		{
			if (!assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
			{
				Add(assembly.Location);
			}
		}

		foreach (string name in new[] { "netstandard", "System.Runtime", "System.ComponentModel" })
		{
			try
			{
				Add(Assembly.Load(name).Location);
			}
			catch (FileNotFoundException)
			{
			}
		}

		return [.. refs];
	}
}
