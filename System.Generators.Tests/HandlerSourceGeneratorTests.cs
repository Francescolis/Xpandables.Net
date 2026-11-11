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
using System.Handlers;
using System.IO;
using System.Linq;
using System.Reflection;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

public sealed class HandlerSourceGeneratorTests
{
	private const string Usings = """
		using System;
		using System.Collections.Generic;
		using System.Handlers;
		using System.Runtime.CompilerServices;
		using System.Threading;
		using System.Threading.Tasks;

		""";

	private const string EveryShape = Usings + """
		namespace Shapes;

		public sealed record Command : IRequest;
		public sealed record Query(int Id) : IRequest<string>;
		public sealed record Numbers : IStreamRequest<int>;
		public sealed record Pages : IStreamPagedRequest<int>;

		public sealed class CommandHandler : IRequestHandler<Command>
		{
			public ValueTask HandleAsync(Command request, CancellationToken cancellationToken = default) => default;
		}

		public sealed class QueryHandler : IRequestHandler<Query, string>
		{
			public ValueTask<string> HandleAsync(Query request, CancellationToken cancellationToken = default) => new("ok");
		}

		public sealed class NumbersHandler : IStreamRequestHandler<Numbers, int>
		{
			public async IAsyncEnumerable<int> HandleAsync(Numbers request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
			{
				await Task.Yield();
				yield return 1;
			}
		}

		public sealed class PagesHandler : IStreamPagedRequestHandler<Pages, int>
		{
			public IAsyncPagedEnumerable<int> HandleAsync(Pages request, CancellationToken cancellationToken = default) =>
				throw new NotSupportedException();
		}

		public sealed class CommandBehavior : IPipelineBehavior<Command>
		{
			public ValueTask HandleAsync(Command request, RequestHandler next, CancellationToken cancellationToken = default) => next();
		}

		public sealed class QueryBehavior : IPipelineBehavior<Query, string>
		{
			public ValueTask<string> HandleAsync(Query request, RequestHandler<string> next, CancellationToken cancellationToken = default) => next();
		}

		public sealed class NumbersBehavior : IStreamPipelineBehavior<Numbers, int>
		{
			public IAsyncEnumerable<int> HandleAsync(Numbers request, StreamRequestHandler<int> next, CancellationToken cancellationToken = default) => next();
		}

		public sealed class PagesBehavior : IStreamPagedPipelineBehavior<Pages, int>
		{
			public IAsyncPagedEnumerable<int> HandleAsync(Pages request, StreamPagedRequestHandler<int> next, CancellationToken cancellationToken = default) => next();
		}

		public sealed class QueryPre : IPipelinePreBehavior<Query>
		{
			public ValueTask HandleAsync(Query request, CancellationToken cancellationToken = default) => default;
		}

		public sealed class NumbersPre : IPipelinePreBehavior<Numbers>
		{
			public ValueTask HandleAsync(Numbers request, CancellationToken cancellationToken = default) => default;
		}

		public sealed class PagesPre : IPipelinePreBehavior<Pages>
		{
			public ValueTask HandleAsync(Pages request, CancellationToken cancellationToken = default) => default;
		}

		public sealed class CommandPost : IPipelinePostBehavior<Command>
		{
			public ValueTask HandleAsync(Command request, CancellationToken cancellationToken = default) => default;
		}

		public sealed class QueryPost : IPipelinePostBehavior<Query, string>
		{
			public ValueTask<string> HandleAsync(Query request, string response, CancellationToken cancellationToken = default) => new(response);
		}

		public sealed class NumbersPost : IStreamPipelinePostBehavior<Numbers, int>
		{
			public IAsyncEnumerable<int> HandleAsync(Numbers request, IAsyncEnumerable<int> response, CancellationToken cancellationToken = default) => response;
		}

		public sealed class PagesPost : IStreamPagedPipelinePostBehavior<Pages, int>
		{
			public IAsyncPagedEnumerable<int> HandleAsync(Pages request, IAsyncPagedEnumerable<int> response, CancellationToken cancellationToken = default) => response;
		}

		public sealed class CommandFailure : IRequestHandlerException<Command>
		{
			public ValueTask HandleAsync(Command request, Exception exception, CancellationToken cancellationToken = default) => default;
		}

		public sealed class QueryFailure : IRequestHandlerException<Query, string>
		{
			public ValueTask<string> HandleAsync(Query request, Exception exception, CancellationToken cancellationToken = default) => new("fallback");
		}

		public sealed class NumbersFailure : IRequestHandlerException<Numbers, int>
		{
			public ValueTask<int> HandleAsync(Numbers request, Exception exception, CancellationToken cancellationToken = default) => new(-1);
		}

		public sealed class PagesFailure : IRequestHandlerException<Pages, int>
		{
			public ValueTask<int> HandleAsync(Pages request, Exception exception, CancellationToken cancellationToken = default) => new(-1);
		}
		""";

	[Fact]
	public void Output_Compiles_ForEveryShape()
	{
		GeneratorRun run = Run(EveryShape, "Shapes");

		Assert.Empty(run.Errors);
		Assert.Contains("AddXRequestHandler<global::Shapes.Command, global::Shapes.CommandHandler>(services)", run.Output);
		Assert.Contains("AddXRequestHandler<global::Shapes.Query, string, global::Shapes.QueryHandler>(services)", run.Output);
		Assert.Contains("AddXStreamRequestHandler<global::Shapes.Numbers, int, global::Shapes.NumbersHandler>(services)", run.Output);
		Assert.Contains("AddXStreamPagedRequestHandler<global::Shapes.Pages, int, global::Shapes.PagesHandler>(services)", run.Output);
		Assert.Contains("AddXPipelineBehavior<global::Shapes.Command, global::Shapes.CommandBehavior>(services)", run.Output);
		Assert.Contains("AddXStreamPagedPipelinePostBehavior<global::Shapes.Pages, int, global::Shapes.PagesPost>(services)", run.Output);
		Assert.Contains("AddXRequestHandlerException<global::Shapes.Command, global::Shapes.CommandFailure>(services)", run.Output);
	}

	[Fact]
	public void PreBehaviors_AreRegistered_ForEveryShape()
	{
		GeneratorRun run = Run(EveryShape, "Shapes");

		Assert.Contains("AddXPipelinePreBehavior<global::Shapes.Query, global::Shapes.QueryPre>(services)", run.Output);
		Assert.Contains("AddXPipelinePreBehavior<global::Shapes.Numbers, global::Shapes.NumbersPre>(services)", run.Output);
		Assert.Contains("AddXPipelinePreBehavior<global::Shapes.Pages, global::Shapes.PagesPre>(services)", run.Output);
	}

	[Fact]
	public void StreamAndPagedExceptionHandlers_AreRegistered()
	{
		GeneratorRun run = Run(EveryShape, "Shapes");

		Assert.Contains("AddXStreamRequestHandlerException<global::Shapes.Numbers, int, global::Shapes.NumbersFailure>(services)", run.Output);
		Assert.Contains("AddXStreamPagedRequestHandlerException<global::Shapes.Pages, int, global::Shapes.PagesFailure>(services)", run.Output);
		Assert.Contains("AddXRequestHandlerException<global::Shapes.Query, string, global::Shapes.QueryFailure>(services)", run.Output);
	}

	[Fact]
	public void Output_HasAutoGeneratedHeaderAndNullable()
	{
		GeneratorRun run = Run(EveryShape, "Shapes");

		Assert.StartsWith("// <auto-generated/>", run.Output, StringComparison.Ordinal);
		Assert.Contains("#nullable enable", run.Output);
		Assert.Equal("ShapesHandlerRegistrations.g.cs", run.HintName);
	}

	[Fact]
	public void GeneratedMediator_IsNotEmitted()
	{
		GeneratorRun run = Run(EveryShape, "Shapes");

		Assert.Single(run.Result.GeneratedTrees);
		Assert.DoesNotContain("GeneratedMediator :", run.Output);
		Assert.DoesNotContain("PipelineCache", run.Output);
	}

	[Fact]
	public void LegacyNames_AreNotEmitted()
	{
		// No [Obsolete] member (owner rule): the 10.0 names AddXHandlersGenerated() and AddMediator() are gone.
		GeneratorRun run = Run(EveryShape, "Shapes");

		Assert.DoesNotContain("AddXHandlersGenerated", run.Output);
		Assert.DoesNotContain("GeneratedMediatorRegistration", run.Output);
		Assert.DoesNotContain("Obsolete", run.Output);
	}

	[Fact]
	public void TwoLibraries_OneConsumer_Compiles()
	{
		MetadataReference libA = Run(Library("LibA"), "LibA").Reference;
		MetadataReference libB = Run(Library("LibB"), "LibB").Reference;
		const string consumer = """
			namespace Consumer;

			public static class Startup
			{
				public static void Configure(Microsoft.Extensions.DependencyInjection.IServiceCollection services)
				{
					System.Handlers.Generated.LibAHandlerRegistrations.AddXLibAHandlers(services);
					System.Handlers.Generated.LibBHandlerRegistrations.AddXLibBHandlers(services);
				}
			}
			""";

		GeneratorRun run = Run(consumer, "Consumer", libA, libB);

		Assert.Empty(run.Errors);
		Assert.Empty(run.Result.GeneratedTrees);

		static string Library(string name) => Usings + $$"""
			namespace {{name}};

			public sealed record Ping : IRequest<string>;

			public sealed class PingHandler : IRequestHandler<Ping, string>
			{
				public ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("{{name}}");
			}
			""";
	}

	[Theory]
	[InlineData("My.App-2", "MyApp2")]
	[InlineData("2Fast", "_2Fast")]
	[InlineData("system.handlers.tests", "SystemHandlersTests")]
	public void AssemblyName_IsSanitized(string assemblyName, string expected)
	{
		GeneratorRun run = Run(EveryShape, assemblyName);

		Assert.Empty(run.Errors);
		Assert.Contains($"public static class {expected}HandlerRegistrations", run.Output);
		Assert.Contains($"AddX{expected}Handlers(", run.Output);
	}

	[Fact]
	public void UnrelatedEdit_KeepsOutputCached()
	{
		CSharpCompilation compilation = Compile(EveryShape, "Shapes", OutputKind.DynamicallyLinkedLibrary);
		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			[new HandlerSourceGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
		driver = driver.RunGenerators(compilation);

		CSharpCompilation edited = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(
			"namespace Other; public sealed class Unrelated : System.IDisposable { public void Dispose() { } }"));
		GeneratorRunResult result = driver.RunGenerators(edited).GetRunResult().Results[0];

		IncrementalGeneratorRunStep[] outputs = [.. result.TrackedOutputSteps.SelectMany(step => step.Value)];
		Assert.NotEmpty(outputs);
		Assert.All(
			outputs.SelectMany(step => step.Outputs),
			output => Assert.True(
				output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
				$"output step was {output.Reason}"));
	}

	[Fact]
	public void OpenGenericBehavior_IsClosedPerRequest()
	{
		const string source = Usings + """
			namespace Open;

			public sealed record Text : IRequest<string>, ICacheableRequest { public string CacheKey => "t"; }
			public sealed record Number : IRequest<int>;
			public sealed record Numbers : IStreamRequest<int>;

			public sealed class TextHandler : IRequestHandler<Text, string>
			{
				public ValueTask<string> HandleAsync(Text request, CancellationToken cancellationToken = default) => new("t");
			}

			public sealed class NumberHandler : IRequestHandler<Number, int>
			{
				public ValueTask<int> HandleAsync(Number request, CancellationToken cancellationToken = default) => new(1);
			}

			public sealed class Logging<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>
			{
				public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
			}

			public sealed class CacheOnly<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>, ICacheableRequest
			{
				public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
			}

			public sealed class ReferenceOnly<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>
				where TResponse : class
			{
				public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
			}

			public sealed class Audit<TRequest> : IPipelinePreBehavior<TRequest>
				where TRequest : class, IRequestBase
			{
				public ValueTask HandleAsync(TRequest request, CancellationToken cancellationToken = default) => default;
			}

			public sealed class Unused<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>, IDisposable
			{
				public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
			}
			""";

		GeneratorRun run = Run(source, "Open");

		Assert.Empty(run.Errors);
		Assert.Contains("AddXPipelineBehavior<global::Open.Text, string, global::Open.Logging<global::Open.Text, string>>(services)", run.Output);
		Assert.Contains("AddXPipelineBehavior<global::Open.Number, int, global::Open.Logging<global::Open.Number, int>>(services)", run.Output);
		Assert.Contains("global::Open.CacheOnly<global::Open.Text, string>", run.Output);
		Assert.DoesNotContain("global::Open.CacheOnly<global::Open.Number, int>", run.Output);
		Assert.Contains("global::Open.ReferenceOnly<global::Open.Text, string>", run.Output);
		Assert.DoesNotContain("global::Open.ReferenceOnly<global::Open.Number, int>", run.Output);
		Assert.Contains("AddXPipelinePreBehavior<global::Open.Numbers, global::Open.Audit<global::Open.Numbers>>(services)", run.Output);
		Assert.DoesNotContain("global::Open.Unused<", run.Output);
		Diagnostic unused = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG002");
		Assert.Equal(DiagnosticSeverity.Warning, unused.Severity);
		Assert.Contains("Unused", unused.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // the AspNetCore.Net behaviors are built-ins closed per marked request, never application open behaviors
	public void BuiltInAspNetCoreBehaviors_DeclaredInALibrary_AreNotClosedNorReported()
	{
		const string source = Usings + """
			namespace System.Handlers;

			public sealed record Query : IRequest<int>;
			public sealed class QueryHandler : IRequestHandler<Query, int> { public ValueTask<int> HandleAsync(Query request, CancellationToken cancellationToken = default) => new(1); }

			public sealed class ValidationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>, IDisposable
			{
				public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
			}

			public sealed class DataUnitOfWorkBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>
			{
				public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
			}

			public sealed class IdempotencyBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>
			{
				public ValueTask<TResponse> HandleAsync(
					TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) =>
					next();
			}

			public sealed class IdempotencyBehavior<TRequest> : IPipelineBehavior<TRequest>
				where TRequest : class, IRequest
			{
				public ValueTask HandleAsync(
					TRequest request, RequestHandler next, CancellationToken cancellationToken = default) => next();
			}
			""";

		GeneratorRun run = Run(source, "Builtins");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain(run.Diagnostics, diagnostic => diagnostic.Id == "XHG002");
		Assert.DoesNotContain("DataUnitOfWorkBehavior<global::System.Handlers.Query", run.Output);
		Assert.DoesNotContain("IdempotencyBehavior<global::System.Handlers.Query", run.Output);
	}

	private const string AspNetCoreBehaviorStubs = """
		namespace System.ComponentModel.DataAnnotations { public interface IRequiresValidation { } }

		""" + AspNetCoreRegistrationStubs;

	private const string AspNetCoreRegistrationStubs = """
		namespace Microsoft.Extensions.DependencyInjection
		{
			public static class AspNetCoreBehaviorServiceCollectionExtensions
			{
				public static IServiceCollection AddXValidationBehavior<TRequest>(this IServiceCollection services)
					where TRequest : class, System.Handlers.IRequest, System.ComponentModel.DataAnnotations.IRequiresValidation => services;
				public static IServiceCollection AddXValidationBehavior<TRequest, TResponse>(this IServiceCollection services)
					where TRequest : class, System.Handlers.IRequest<TResponse>, System.ComponentModel.DataAnnotations.IRequiresValidation => services;
				public static IServiceCollection AddXStreamValidationBehavior<TRequest, TResponse>(this IServiceCollection services)
					where TRequest : class, System.Handlers.IStreamRequest<TResponse>, System.ComponentModel.DataAnnotations.IRequiresValidation => services;
				public static IServiceCollection AddXStreamPagedValidationBehavior<TRequest, TResponse>(this IServiceCollection services)
					where TRequest : class, System.Handlers.IStreamPagedRequest<TResponse>, System.ComponentModel.DataAnnotations.IRequiresValidation => services;
				public static IServiceCollection AddXDataUnitOfWorkBehavior<TRequest>(this IServiceCollection services)
					where TRequest : class, System.Handlers.IRequest, System.Data.IRequiresDataUnitOfWork => services;
				public static IServiceCollection AddXDataUnitOfWorkBehavior<TRequest, TResponse>(this IServiceCollection services)
					where TRequest : class, System.Handlers.IRequest<TResponse>, System.Data.IRequiresDataUnitOfWork => services;
				public static IServiceCollection AddXIdempotencyBehavior<TRequest>(this IServiceCollection services)
					where TRequest : class, System.Handlers.IRequest, System.Handlers.IIdempotentRequest, System.Data.IRequiresDataUnitOfWork => services;
				public static IServiceCollection AddXIdempotencyBehavior<TRequest, TResponse>(this IServiceCollection services)
					where TRequest : class, System.Handlers.IRequest<TResponse>, System.Handlers.IIdempotentRequest, System.Data.IRequiresDataUnitOfWork => services;
				public static IServiceCollection AddXIdempotencyKey<TRequest>(this IServiceCollection services, System.Func<TRequest, string, TRequest> setKey)
					where TRequest : class, System.Handlers.IIdempotentRequest => services;
			}
		}

		""";

	[Fact] // validation and unit of work closed per marker when AspNetCore.Net is referenced
	public void ValidationAndUnitOfWork_EmittedClosed_WhenAspNetCoreNetIsReferenced()
	{
		const string source = Usings + AspNetCoreBehaviorStubs + """
			namespace Marked2
			{
				public sealed record Both : IRequest<int>, System.ComponentModel.DataAnnotations.IRequiresValidation, System.Data.IRequiresDataUnitOfWork;
				public sealed record Plain : IRequest<int>;
				public sealed record Numbers : IStreamRequest<int>, System.ComponentModel.DataAnnotations.IRequiresValidation;
				public sealed record Ship : IRequest, System.ComponentModel.DataAnnotations.IRequiresValidation, System.Data.IRequiresDataUnitOfWork;
				public sealed record Pages : IStreamPagedRequest<int>, System.ComponentModel.DataAnnotations.IRequiresValidation;
				public sealed class ShipHandler : IRequestHandler<Ship> { public ValueTask HandleAsync(Ship request, CancellationToken cancellationToken = default) => default; }
				public sealed class PagesHandler : IStreamPagedRequestHandler<Pages, int>
				{
					public IAsyncPagedEnumerable<int> HandleAsync(Pages request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
				}

				public sealed class BothHandler : IRequestHandler<Both, int> { public ValueTask<int> HandleAsync(Both request, CancellationToken cancellationToken = default) => new(1); }
				public sealed class PlainHandler : IRequestHandler<Plain, int> { public ValueTask<int> HandleAsync(Plain request, CancellationToken cancellationToken = default) => new(2); }
				public sealed class NumbersHandler : IStreamRequestHandler<Numbers, int>
				{
					public async IAsyncEnumerable<int> HandleAsync(Numbers request, [EnumeratorCancellation] CancellationToken cancellationToken = default) { await Task.Yield(); yield return 1; }
				}
			}
			""";

		GeneratorRun run = Run(source, "Marked2", DataReference());

		Assert.Empty(run.Errors);
		Assert.DoesNotContain("HandlerBehaviors", run.Output);
		Assert.Contains("AspNetCoreBehaviorServiceCollectionExtensions.AddXValidationBehavior<global::Marked2.Both, int>(services)", run.Output);
		Assert.Contains("AspNetCoreBehaviorServiceCollectionExtensions.AddXDataUnitOfWorkBehavior<global::Marked2.Both, int>(services)", run.Output);
		Assert.DoesNotContain("AddXValidationBehavior<global::Marked2.Plain", run.Output);
		// Every shape the behaviors serve, a command without a response included.
		Assert.Contains("AspNetCoreBehaviorServiceCollectionExtensions.AddXValidationBehavior<global::Marked2.Ship>(services)", run.Output);
		Assert.Contains("AspNetCoreBehaviorServiceCollectionExtensions.AddXDataUnitOfWorkBehavior<global::Marked2.Ship>(services)", run.Output);
		Assert.Contains("AspNetCoreBehaviorServiceCollectionExtensions.AddXStreamValidationBehavior<global::Marked2.Numbers, int>(services)", run.Output);
		Assert.Contains("AspNetCoreBehaviorServiceCollectionExtensions.AddXStreamPagedValidationBehavior<global::Marked2.Pages, int>(services)", run.Output);
	}

	[Fact] // a marker no behavior can serve is reported
	public void UnitOfWorkOnAStream_ReportsXHG004()
	{
		const string source = Usings + AspNetCoreBehaviorStubs + """
			namespace Marked5
			{
				public sealed record Numbers : IStreamRequest<int>, System.Data.IRequiresDataUnitOfWork;
				public sealed class NumbersHandler : IStreamRequestHandler<Numbers, int>
				{
					public async IAsyncEnumerable<int> HandleAsync(Numbers request, [EnumeratorCancellation] CancellationToken cancellationToken = default) { await Task.Yield(); yield return 1; }
				}
			}
			""";

		GeneratorRun run = Run(source, "Marked5", DataReference());

		Assert.Equal(["XHG004"], run.Errors.Select(error => error.Id));
		Diagnostic diagnostic = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG004");
		Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
		Assert.Contains("Marked5.Numbers", diagnostic.GetMessage(), StringComparison.Ordinal);
		Assert.DoesNotContain("AddXDataUnitOfWorkBehavior<global::Marked5.Numbers", run.Output);
	}

	[Fact] // each marker no behavior serves is reported once
	public void ValueTypeRequestWithBothMarkers_ReportsXHG004ForEachMarker()
	{
		const string source = Usings + """
			namespace ValueMarked
			{
				public readonly record struct Ping : IRequest<int>, System.ComponentModel.DataAnnotations.IRequiresValidation, System.Data.IRequiresDataUnitOfWork;
				public sealed class PingHandler : IRequestHandler<Ping, int> { public ValueTask<int> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new(1); }
			}
			""";

		GeneratorRun run = Run(source, "ValueMarked", DataReference(), ValidationsReference());

		string[] markers =
			[.. run.Diagnostics.Where(diagnostic => diagnostic.Id == "XHG004").Select(d => d.GetMessage())];
		Assert.Equal(2, markers.Length);
		Assert.Contains(markers, message => message.Contains("IRequiresValidation", StringComparison.Ordinal));
		Assert.Contains(markers, message => message.Contains("IRequiresDataUnitOfWork", StringComparison.Ordinal));
	}

	[Fact] // a value-type request of a library is reported where the consumer handles it, not in the library
	public void ValueTypeRequestOfALibrary_ReportsXHG004AtTheHandlerOfTheConsumer()
	{
		const string library = Usings + """
			namespace StructContracts
			{
				public readonly record struct Ship : IRequest, System.Data.IRequiresDataUnitOfWork;
			}
			""";
		const string consumer = Usings + """
			namespace StructHandlers
			{
				public sealed class ShipHandler : IRequestHandler<StructContracts.Ship> { public ValueTask HandleAsync(StructContracts.Ship request, CancellationToken cancellationToken = default) => default; }
			}
			""";

		GeneratorRun contracts = Run(library, "StructContracts", DataReference());
		GeneratorRun run = Run(consumer, "StructHandlers", DataReference(), contracts.Reference);

		Assert.DoesNotContain(contracts.Diagnostics, diagnostic => diagnostic.Id == "XHG004");
		Diagnostic unserved = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG004");
		Assert.True(unserved.Location.IsInSource);
		string text = unserved.Location.SourceTree!.GetText().ToString(unserved.Location.SourceSpan);
		Assert.Contains("ShipHandler", text, StringComparison.Ordinal);
	}

	[Fact] // A1: an application that handles a marked request needs the package of its behavior
	public void MarkersOfAspNetCoreNet_InAnApplicationWithoutTheReference_ReportXHG005()
	{
		const string source = Usings + """
			namespace NoWeb
			{
				public static class Program { public static void Main() { } }
				public sealed record CreateOrder : IRequest<int>, System.ComponentModel.DataAnnotations.IRequiresValidation, System.Data.IRequiresDataUnitOfWork;
				public sealed class CreateOrderHandler : IRequestHandler<CreateOrder, int> { public ValueTask<int> HandleAsync(CreateOrder request, CancellationToken cancellationToken = default) => new(1); }
			}
			""";

		GeneratorRun run = RunApplication(source, "NoWeb", DataReference(), ValidationsReference());

		Diagnostic[] missing = [.. run.Diagnostics.Where(diagnostic => diagnostic.Id == "XHG005")];
		Assert.Equal(2, missing.Length);
		Assert.All(missing, diagnostic =>
		{
			Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
			Assert.Contains("NoWeb.CreateOrder", diagnostic.GetMessage(), StringComparison.Ordinal);
			Assert.Contains("Xpandables.AspNetCore.Net", diagnostic.GetMessage(), StringComparison.Ordinal);
		});
		Assert.Contains(missing, diagnostic => Mentions(diagnostic, "IRequiresValidation"));
		Assert.Contains(missing, diagnostic => Mentions(diagnostic, "IRequiresDataUnitOfWork"));
		Assert.DoesNotContain("AddXValidationBehavior", run.Output);
	}

	[Fact] // A1: a marked request of a library handled in the application is reported at its handler
	public void MarkedRequestOfALibrary_HandledInAnApplicationWithoutTheReference_ReportsXHG005AtTheHandler()
	{
		const string library = Usings + """
			namespace AppContracts
			{
				public sealed record Ship : IRequest, System.Data.IRequiresDataUnitOfWork;
			}
			""";
		const string consumer = Usings + """
			namespace AppHandlers
			{
				public static class Program { public static void Main() { } }
				public sealed class ShipHandler : IRequestHandler<AppContracts.Ship> { public ValueTask HandleAsync(AppContracts.Ship request, CancellationToken cancellationToken = default) => default; }
			}
			""";

		MetadataReference contracts = Run(library, "AppContracts", DataReference()).Reference;
		GeneratorRun run = RunApplication(consumer, "AppHandlers", DataReference(), contracts);

		Diagnostic missing = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG005");
		Assert.True(missing.Location.IsInSource);
		string handler = missing.Location.SourceTree!.GetText().ToString(missing.Location.SourceSpan);
		Assert.Contains("ShipHandler", handler, StringComparison.Ordinal);
	}

	private const string MarkedLibrary = Usings + """
		namespace WorkerLib
		{
			public sealed record Charge : IRequest<int>, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
			{
				public string IdempotencyKey { get; init; } = "";
			}

			public sealed record Ping : IRequest<int>, ICacheableRequest
			{
				public string CacheKey => "ping";
			}

			public sealed class ChargeHandler : IRequestHandler<Charge, int>
			{
				public ValueTask<int> HandleAsync(Charge request, CancellationToken cancellationToken = default) =>
					new(1);
			}

			public sealed class PingHandler : IRequestHandler<Ping, int>
			{
				public ValueTask<int> HandleAsync(Ping request, CancellationToken cancellationToken = default) =>
					new(2);
			}
		}
		""";

	private const string WorkerProgram = """
		namespace Worker
		{
			public static class Program { public static void Main() { } }
		}
		""";

	[Fact] // A1: a worker host without the package registers a library's handlers, whose requests would run unprotected
	public void ApplicationWithoutTheReference_OverALibraryHandlingMarkedRequests_ReportsXHG005()
	{
		GeneratorRun lib = Run(MarkedLibrary, "WorkerLib", DataReference());
		GeneratorRun worker = RunApplication(Usings + WorkerProgram, "Worker", DataReference(), lib.Reference);

		Assert.DoesNotContain(lib.Diagnostics, diagnostic => diagnostic.Id == "XHG005");
		Diagnostic[] missing = [.. worker.Diagnostics.Where(diagnostic => diagnostic.Id == "XHG005")];
		Assert.Equal(2, missing.Length);
		Assert.All(missing, diagnostic =>
		{
			Assert.Equal(Location.None, diagnostic.Location);
			Assert.True(Mentions(diagnostic, "'WorkerLib.Charge', declared in WorkerLib,"));
		});
		Assert.Contains(missing, diagnostic => Mentions(diagnostic, "IIdempotentRequest"));
		Assert.Contains(missing, diagnostic => Mentions(diagnostic, "IRequiresDataUnitOfWork"));
	}

	[Fact] // A1: the host that references the package closes the library's behaviors instead
	public void ApplicationWithTheReference_OverTheSameLibrary_ReportsNothing()
	{
		GeneratorRun lib = Run(MarkedLibrary, "WorkerLib", DataReference());
		GeneratorRun host = RunApplication(
			Usings + AspNetCoreRegistrationStubs + WorkerProgram,
			"WebHost",
			DataReference(),
			ValidationsReference(),
			lib.Reference);

		Assert.Empty(host.Errors);
		Assert.Contains(IdempotencyBehavior + "WorkerLib.Charge, int>(services)", host.Output);
	}

	[Fact] // A1: a client over a contracts-only library (no handlers, no registration) runs none of its requests
	public void ApplicationWithoutTheReference_OverAContractsOnlyLibrary_ReportsNothing()
	{
		const string contracts = Usings + """
			namespace ShopContracts
			{
				public sealed record PlaceOrder : IRequest<int>, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
				{
					public string IdempotencyKey { get; init; } = "";
				}
			}
			""";

		GeneratorRun lib = Run(contracts, "ShopContracts", DataReference());
		GeneratorRun client = RunApplication(Usings + WorkerProgram, "ShopClient", DataReference(), lib.Reference);

		Assert.Empty(lib.Result.GeneratedTrees);
		Assert.DoesNotContain(client.Diagnostics, diagnostic => diagnostic.Id == "XHG005");
	}

	[Fact] // A1: neither a library over the marked library nor a host over unmarked requests is reported
	public void LibraryOverMarkedRequests_AndApplicationOverUnmarkedOnes_ReportNothing()
	{
		const string unmarked = Usings + """
			namespace PlainLib
			{
				public sealed record Ping : IRequest<int>, ICacheableRequest
				{
					public string CacheKey => "ping";
				}

				public sealed class PingHandler : IRequestHandler<Ping, int>
				{
					public ValueTask<int> HandleAsync(Ping request, CancellationToken cancellationToken = default) =>
						new(2);
				}
			}
			""";

		MetadataReference marked = Run(MarkedLibrary, "WorkerLib", DataReference()).Reference;
		GeneratorRun library = Run(Usings + "namespace Middle { }", "Middle", DataReference(), marked);
		GeneratorRun worker = RunApplication(
			Usings + WorkerProgram, "Worker", DataReference(), Run(unmarked, "PlainLib").Reference);

		Assert.DoesNotContain(library.Diagnostics, diagnostic => diagnostic.Id == "XHG005");
		Assert.DoesNotContain(worker.Diagnostics, diagnostic => diagnostic.Id == "XHG005");
	}

	[Fact] // A1: one XHG005 per marker of a request type, whatever the number of its shapes
	public void TwoShapes_WithoutTheReference_ReportOneXHG005PerMarker()
	{
		const string source = Usings + """
			namespace Dual
			{
				public static class Program { public static void Main() { } }
				public sealed record Both : IRequest, IRequest<int>, System.Data.IRequiresDataUnitOfWork;
				public sealed class BothHandler : IRequestHandler<Both>, IRequestHandler<Both, int>
				{
					public ValueTask HandleAsync(Both request, CancellationToken cancellationToken = default) =>
						default;
					ValueTask<int> IRequestHandler<Both, int>.HandleAsync(Both request, CancellationToken token) =>
						new(1);
				}
			}
			""";

		GeneratorRun run = RunApplication(source, "Dual", DataReference());

		Diagnostic missing = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG005");
		Assert.Contains("IRequiresDataUnitOfWork", missing.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // A1: the caching behavior serves void and response requests only
	public void CacheableStream_ReportsXHG004()
	{
		const string source = Usings + """
			namespace Cached
			{
				public sealed record Numbers : IStreamRequest<int>, ICacheableRequest
				{
					public string CacheKey => "n";
				}

				public sealed record Pages : IStreamPagedRequest<int>, ICacheableRequest
				{
					public string CacheKey => "p";
				}
			}
			""";

		GeneratorRun run = Run(source, "Cached");

		Diagnostic[] unserved = [.. run.Diagnostics.Where(diagnostic => diagnostic.Id == "XHG004")];
		Assert.Equal(2, unserved.Length);
		Assert.All(unserved, diagnostic => Assert.True(Mentions(diagnostic, "ICacheableRequest")));
		Assert.Contains(unserved, diagnostic =>
			Mentions(diagnostic, "'Cached.Numbers'") && Mentions(diagnostic, "stream request"));
		Assert.Contains(unserved, diagnostic =>
			Mentions(diagnostic, "'Cached.Pages'") && Mentions(diagnostic, "paged request"));
	}

	[Fact] // A1: a library declares and handles marked requests without the package; its host closes their behaviors
	public void MarkedRequests_InALibraryWithoutTheReference_ReportNothing()
	{
		const string source = Usings + """
			namespace LibOnly
			{
				public sealed record CreateOrder : IRequest<int>, System.ComponentModel.DataAnnotations.IRequiresValidation, System.Data.IRequiresDataUnitOfWork;
				public sealed class CreateOrderHandler : IRequestHandler<CreateOrder, int> { public ValueTask<int> HandleAsync(CreateOrder request, CancellationToken cancellationToken = default) => new(1); }
			}
			""";

		GeneratorRun run = Run(source, "LibOnly", DataReference(), ValidationsReference());

		Assert.Empty(run.Errors);
		Assert.DoesNotContain(run.Diagnostics, diagnostic => diagnostic.Id == "XHG005");
	}

	[Fact] // A1: an application that only declares a marked request (no handler here) is not reported
	public void MarkedRequest_DeclaredButNotHandledInAnApplication_ReportsNothing()
	{
		const string source = Usings + """
			namespace Declared
			{
				public static class Program { public static void Main() { } }
				public sealed record Ship : IRequest, System.Data.IRequiresDataUnitOfWork;
				public sealed record Ping : IRequest<int>;
				public sealed class PingHandler : IRequestHandler<Ping, int> { public ValueTask<int> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new(1); }
			}
			""";

		GeneratorRun run = RunApplication(source, "Declared", DataReference());

		Assert.DoesNotContain(run.Diagnostics, diagnostic => diagnostic.Id == "XHG005");
	}

	[Fact] // A1: an application that references the package closes the behaviors of its marked requests
	public void MarkedRequests_InAnApplicationWithTheReference_ReportNothing()
	{
		const string source = Usings + AspNetCoreBehaviorStubs + """
			namespace WithWeb
			{
				public static class Program { public static void Main() { } }
				public sealed record CreateOrder : IRequest<int>, System.ComponentModel.DataAnnotations.IRequiresValidation, System.Data.IRequiresDataUnitOfWork;
				public sealed class CreateOrderHandler : IRequestHandler<CreateOrder, int> { public ValueTask<int> HandleAsync(CreateOrder request, CancellationToken cancellationToken = default) => new(1); }
			}
			""";

		GeneratorRun run = RunApplication(source, "WithWeb", DataReference());

		Assert.Empty(run.Errors);
		Assert.DoesNotContain(run.Diagnostics, diagnostic => diagnostic.Id == "XHG005");
		Assert.Contains("AddXValidationBehavior<global::WithWeb.CreateOrder", run.Output, StringComparison.Ordinal);
	}

	[Fact] // A1: a marker no behavior serves on a request declared elsewhere is not a missing package
	public void UnservedMarkerOfALibraryRequest_HandledInAnApplicationWithoutTheReference_ReportsNothing()
	{
		const string library = Usings + """
			namespace StreamContracts
			{
				public sealed record Numbers : IStreamRequest<int>, System.Data.IRequiresDataUnitOfWork;
			}
			""";
		const string consumer = Usings + """
			namespace StreamHandlers
			{
				public static class Program { public static void Main() { } }
				public sealed class NumbersHandler : IStreamRequestHandler<StreamContracts.Numbers, int>
				{
					public async IAsyncEnumerable<int> HandleAsync(StreamContracts.Numbers request, [EnumeratorCancellation] CancellationToken cancellationToken = default) { await Task.Yield(); yield return 1; }
				}
			}
			""";

		MetadataReference contracts = Run(library, "StreamContracts", DataReference()).Reference;
		GeneratorRun run = RunApplication(consumer, "StreamHandlers", DataReference(), contracts);

		Assert.DoesNotContain(run.Diagnostics, diagnostic => diagnostic.Id is "XHG004" or "XHG005");
	}

	[Fact] // A1: an unserved marker and a servable one on the same request are both reported
	public void UnservedAndServableMarkers_InAnApplicationWithoutTheReference_ReportXHG004AndXHG005()
	{
		const string source = Usings + """
			namespace Both
			{
				public static class Program { public static void Main() { } }
				public sealed record Numbers : IStreamRequest<int>, System.ComponentModel.DataAnnotations.IRequiresValidation, System.Data.IRequiresDataUnitOfWork;
				public sealed class NumbersHandler : IStreamRequestHandler<Numbers, int>
				{
					public async IAsyncEnumerable<int> HandleAsync(Numbers request, [EnumeratorCancellation] CancellationToken cancellationToken = default) { await Task.Yield(); yield return 1; }
				}
			}
			""";

		GeneratorRun run = RunApplication(source, "Both", DataReference(), ValidationsReference());

		Diagnostic unserved = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG004");
		Assert.Contains("IRequiresDataUnitOfWork", unserved.GetMessage(), StringComparison.Ordinal);
		Diagnostic missing = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG005");
		Assert.Contains("IRequiresValidation", missing.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // A4: two handlers of one request in one compilation
	public void SecondHandlerOfARequest_ReportsXHG006_AndIsNotRegistered()
	{
		const string source = Usings + """
			namespace Twice;

			public sealed record Ping : IRequest<string>;

			public sealed class FirstPingHandler : IRequestHandler<Ping, string>
			{
				public ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("first");
			}

			public sealed class SecondPingHandler : IRequestHandler<Ping, string>
			{
				public ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("second");
			}
			""";

		GeneratorRun run = Run(source, "Twice");

		Diagnostic duplicate = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG006");
		Assert.Equal(DiagnosticSeverity.Error, duplicate.Severity);
		Assert.Contains("Twice.SecondPingHandler", duplicate.GetMessage(), StringComparison.Ordinal);
		Assert.Contains("Twice.FirstPingHandler", duplicate.GetMessage(), StringComparison.Ordinal);
		Assert.Contains("global::Twice.FirstPingHandler>(services)", run.Output);
		Assert.DoesNotContain("SecondPingHandler", run.Output);
	}

	[Fact] // A4: an excluded second handler is neither registered nor reported
	public void ExcludedSecondHandler_IsNotReportedAsXHG006()
	{
		const string source = Usings + """
			namespace Excluded;

			public sealed class ExcludeFromRegistrationAttribute : System.Attribute;

			public sealed record Ping : IRequest<string>;

			public sealed class FirstPingHandler : IRequestHandler<Ping, string>
			{
				public ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("first");
			}

			[ExcludeFromRegistration]
			public sealed class SecondPingHandler : IRequestHandler<Ping, string>
			{
				public ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("second");
			}
			""";

		GeneratorRun run = Run(source, "Excluded");

		Assert.DoesNotContain(run.Diagnostics, diagnostic => diagnostic.Id == "XHG006");
		Assert.Contains("global::Excluded.FirstPingHandler>(services)", run.Output);
		Assert.DoesNotContain("SecondPingHandler", run.Output);
	}

	[Fact] // A4: handlers of one request type in different shapes are not two handlers of one request
	public void HandlersOfDifferentShapes_ForOneRequestType_DoNotReportXHG006()
	{
		const string source = Usings + """
			namespace Shapes2;

			public sealed record Ping : IRequest<int>, IStreamRequest<int>;

			public sealed class PingHandler : IRequestHandler<Ping, int>
			{
				public ValueTask<int> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new(1);
			}

			public sealed class PingStreamHandler : IStreamRequestHandler<Ping, int>
			{
				public async IAsyncEnumerable<int> HandleAsync(Ping request, [EnumeratorCancellation] CancellationToken cancellationToken = default) { await Task.Yield(); yield return 1; }
			}
			""";

		GeneratorRun run = Run(source, "Shapes2");

		Assert.Contains("global::Shapes2.PingHandler>(services)", run.Output);
		Assert.Contains("global::Shapes2.PingStreamHandler>(services)", run.Output);
		Assert.DoesNotContain(run.Diagnostics, diagnostic => diagnostic.Id == "XHG006");
	}

	[Fact] // A4: the handler in the alphabetically earlier file is kept, whatever the order of the trees
	public void SecondHandler_IsTheOneInTheLaterFilePath()
	{
		const string request = Usings + """
			namespace Files;

			public sealed record Ping : IRequest<string>;
			""";
		const string early = Usings + """
			namespace Files;

			public sealed class EarlyHandler : IRequestHandler<Ping, string>
			{
				public ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("early");
			}
			""";
		const string late = Usings + """
			namespace Files;

			public sealed class LateHandler : IRequestHandler<Ping, string>
			{
				public ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("late");
			}
			""";

		GeneratorRun run = Generate(Compile(
			[
				CSharpSyntaxTree.ParseText(late, path: "Z/Late.cs"),
				CSharpSyntaxTree.ParseText(early, path: "A/Early.cs"),
				CSharpSyntaxTree.ParseText(request, path: "M/Request.cs"),
			],
			"Files",
			OutputKind.DynamicallyLinkedLibrary));

		Diagnostic duplicate = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG006");
		Assert.Contains("Files.LateHandler", duplicate.GetMessage(), StringComparison.Ordinal);
		Assert.Contains("global::Files.EarlyHandler>(services)", run.Output);
		Assert.DoesNotContain("LateHandler", run.Output);
	}

	// Handlers in a library without ASP.NET Core get their behaviors from the application that references
	// AspNetCore.Net.
	[Fact]
	public void Host_ClosesTheBehaviors_OfAReferencedLibrary()
	{
		// The real IRequiresValidation (Xpandables.Validations is referenced): a stub in the library would clash with it in
		// the host (CS0433).
		const string library = Usings + """
			namespace AppLib
			{
				public sealed record CreateOrder : IRequest<int>, System.ComponentModel.DataAnnotations.IRequiresValidation, System.Data.IRequiresDataUnitOfWork;
				public sealed record Ship : IRequest, System.Data.IRequiresDataUnitOfWork;
				internal sealed record Hidden : IRequest<int>, System.Data.IRequiresDataUnitOfWork;
				public sealed record Plain : IRequest<int>;

				public sealed class CreateOrderHandler : IRequestHandler<CreateOrder, int> { public ValueTask<int> HandleAsync(CreateOrder request, CancellationToken cancellationToken = default) => new(1); }
				public sealed class ShipHandler : IRequestHandler<Ship> { public ValueTask HandleAsync(Ship request, CancellationToken cancellationToken = default) => default; }
				internal sealed class HiddenHandler : IRequestHandler<Hidden, int> { public ValueTask<int> HandleAsync(Hidden request, CancellationToken cancellationToken = default) => new(1); }
				public sealed class PlainHandler : IRequestHandler<Plain, int> { public ValueTask<int> HandleAsync(Plain request, CancellationToken cancellationToken = default) => new(2); }
			}
			""";

		// Referenced explicitly: from the loaded assemblies only, it is missing when this test runs alone.
		GeneratorRun lib = Run(library, "AppLib", DataReference(), ValidationsReference());
		Assert.Empty(lib.Errors);
		Assert.DoesNotContain("AddXDataUnitOfWorkBehavior", lib.Output);

		GeneratorRun host = Run(Usings + AspNetCoreRegistrationStubs, "WebHost", DataReference(), ValidationsReference(), lib.Reference);

		Assert.Empty(host.Errors);
		Assert.Contains("public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddXWebHostHandlers(", host.Output);
		Assert.Contains("AspNetCoreBehaviorServiceCollectionExtensions.AddXValidationBehavior<global::AppLib.CreateOrder, int>(services)", host.Output);
		Assert.Contains("AspNetCoreBehaviorServiceCollectionExtensions.AddXDataUnitOfWorkBehavior<global::AppLib.CreateOrder, int>(services)", host.Output);
		Assert.Contains("AspNetCoreBehaviorServiceCollectionExtensions.AddXDataUnitOfWorkBehavior<global::AppLib.Ship>(services)", host.Output);
		Assert.DoesNotContain("AppLib.Hidden", host.Output);
		Assert.DoesNotContain("AppLib.Plain", host.Output);
		Assert.DoesNotContain("AddXExceptionBehavior<global::AppLib", host.Output);
	}

	private const string IdempotencyBehavior =
		"AspNetCoreBehaviorServiceCollectionExtensions.AddXIdempotencyBehavior<global::";
	private const string KeyWith = "(services, static (request, key) => request with { IdempotencyKey = key });";
	private const string KeySet =
		"(services, static (request, key) => { request.IdempotencyKey = key; return request; });";

	[Fact] // A5: an idempotent command gets its behavior and, with a settable key, the header setter
	public void IdempotentRequests_GetTheBehaviorAndTheKeySetter()
	{
		const string source = Usings + AspNetCoreBehaviorStubs + """
			namespace Pay
			{
				public sealed record Charge(int Amount) : IRequest<int>, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
				{
					public string IdempotencyKey { get; init; } = "";
				}

				public sealed class Refund : IRequest, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
				{
					public string IdempotencyKey { get; set; } = "";
				}

				public sealed record Fixed : IRequest, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
				{
					public string IdempotencyKey => "fixed";
				}

				public sealed class Guarded : IRequest, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
				{
					public string IdempotencyKey { get; private set; } = "";
				}

				public sealed class Coded : IRequest, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
				{
					public System.Guid IdempotencyKey { get; set; }
					string IIdempotentRequest.IdempotencyKey => IdempotencyKey.ToString();
				}

				public sealed class ChargeHandler : IRequestHandler<Charge, int> { public ValueTask<int> HandleAsync(Charge request, CancellationToken cancellationToken = default) => new(1); }
				public sealed class RefundHandler : IRequestHandler<Refund> { public ValueTask HandleAsync(Refund request, CancellationToken cancellationToken = default) => default; }
				public sealed class FixedHandler : IRequestHandler<Fixed> { public ValueTask HandleAsync(Fixed request, CancellationToken cancellationToken = default) => default; }
				public sealed class GuardedHandler : IRequestHandler<Guarded> { public ValueTask HandleAsync(Guarded request, CancellationToken cancellationToken = default) => default; }
				public sealed class CodedHandler : IRequestHandler<Coded> { public ValueTask HandleAsync(Coded request, CancellationToken cancellationToken = default) => default; }
			}
			""";

		GeneratorRun run = Run(source, "Pay", DataReference());

		Assert.Empty(run.Errors);
		Assert.Contains(IdempotencyBehavior + "Pay.Charge, int>(services)", run.Output);
		Assert.Contains(IdempotencyBehavior + "Pay.Refund>(services)", run.Output);
		Assert.Contains(IdempotencyBehavior + "Pay.Fixed>(services)", run.Output);
		Assert.Contains("AddXIdempotencyKey<global::Pay.Charge>" + KeyWith, run.Output);
		Assert.Contains("AddXIdempotencyKey<global::Pay.Refund>" + KeySet, run.Output);
		Assert.DoesNotContain("AddXIdempotencyKey<global::Pay.Fixed>", run.Output);
		// A setter generated code cannot reach is no setter.
		Assert.Contains(IdempotencyBehavior + "Pay.Guarded>(services)", run.Output);
		Assert.DoesNotContain("AddXIdempotencyKey<global::Pay.Guarded>", run.Output);
		// A key of another type than the interface's string is no setter either.
		Assert.Contains(IdempotencyBehavior + "Pay.Coded>(services)", run.Output);
		Assert.DoesNotContain("AddXIdempotencyKey<global::Pay.Coded>", run.Output);
	}

	[Fact] // A5: the guarantee needs the transaction
	public void IdempotentRequestWithoutUnitOfWork_ReportsXHG007()
	{
		const string source = Usings + AspNetCoreBehaviorStubs + """
			namespace Loose
			{
				public sealed record Charge : IRequest<int>, IIdempotentRequest { public string IdempotencyKey { get; init; } = ""; }
				public sealed class ChargeHandler : IRequestHandler<Charge, int> { public ValueTask<int> HandleAsync(Charge request, CancellationToken cancellationToken = default) => new(1); }
			}
			""";

		GeneratorRun run = Run(source, "Loose", DataReference());

		Diagnostic loose = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG007");
		Assert.Equal(DiagnosticSeverity.Error, loose.Severity);
		Assert.Contains("Loose.Charge", loose.GetMessage(), StringComparison.Ordinal);
		Assert.DoesNotContain("AddXIdempotencyBehavior", run.Output);
	}

	[Fact] // A5: a stream has no transaction to store its response in
	public void IdempotentStream_ReportsXHG004()
	{
		const string source = Usings + AspNetCoreBehaviorStubs + """
			namespace Streamed
			{
				public sealed record Numbers : IStreamRequest<int>, IIdempotentRequest { public string IdempotencyKey => "k"; }
				public sealed class NumbersHandler : IStreamRequestHandler<Numbers, int>
				{
					public async IAsyncEnumerable<int> HandleAsync(Numbers request, [EnumeratorCancellation] CancellationToken cancellationToken = default) { await Task.Yield(); yield return 1; }
				}
			}
			""";

		GeneratorRun run = Run(source, "Streamed", DataReference());

		Diagnostic unserved = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG004");
		Assert.Contains("IIdempotentRequest", unserved.GetMessage(), StringComparison.Ordinal);
		Assert.DoesNotContain(run.Diagnostics, diagnostic => diagnostic.Id == "XHG007");
	}

	[Fact] // A5: the behavior takes a reference type; a value-type request is reported at its handler
	public void IdempotentValueType_ReportsXHG004()
	{
		const string source = Usings + AspNetCoreBehaviorStubs + """
			namespace Valued
			{
				public readonly record struct Tick : IRequest<int>, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork { public string IdempotencyKey => "k"; }
				public sealed class TickHandler : IRequestHandler<Tick, int> { public ValueTask<int> HandleAsync(Tick request, CancellationToken cancellationToken = default) => new(1); }
			}
			""";

		GeneratorRun run = Run(source, "Valued", DataReference());

		Assert.Contains(run.Diagnostics, diagnostic => diagnostic.Id == "XHG004"
			&& diagnostic.GetMessage().Contains("IIdempotentRequest", StringComparison.Ordinal));
		Assert.DoesNotContain("AddXIdempotency", run.Output);
	}

	[Fact] // A1: the idempotency behavior lives in Xpandables.AspNetCore.Net too
	public void IdempotentRequest_WithoutAspNetCoreNet_ReportsXHG005()
	{
		const string source = Usings + """
			namespace NoWebPay
			{
				public static class Program { public static void Main() { } }
				public sealed record Charge : IRequest<int>, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork { public string IdempotencyKey { get; init; } = ""; }
				public sealed class ChargeHandler : IRequestHandler<Charge, int> { public ValueTask<int> HandleAsync(Charge request, CancellationToken cancellationToken = default) => new(1); }
			}
			""";

		GeneratorRun run = RunApplication(source, "NoWebPay", DataReference());

		Assert.Contains(run.Diagnostics, diagnostic => diagnostic.Id == "XHG005"
			&& diagnostic.GetMessage().Contains("IIdempotentRequest", StringComparison.Ordinal));
	}

	[Fact] // A1, A5: a host with Xpandables.AspNetCore.Net closes the idempotency of library requests
	public void Host_ClosesTheIdempotencyBehavior_OfAReferencedLibrary()
	{
		const string library = Usings + """
			namespace PayLib
			{
				public sealed record Charge(int Amount) : IRequest<int>, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
				{
					public string IdempotencyKey { get; init; } = "";
				}

				public sealed record Locked : IRequest, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
				{
					public string IdempotencyKey { get; internal init; } = "";
				}

				public sealed class ChargeHandler : IRequestHandler<Charge, int> { public ValueTask<int> HandleAsync(Charge request, CancellationToken cancellationToken = default) => new(1); }
				public sealed class LockedHandler : IRequestHandler<Locked> { public ValueTask HandleAsync(Locked request, CancellationToken cancellationToken = default) => default; }
			}
			""";

		GeneratorRun lib = Run(library, "PayLib", DataReference());
		Assert.Empty(lib.Errors);
		Assert.DoesNotContain("AddXIdempotencyBehavior", lib.Output);

		GeneratorRun host = Run(
			Usings + AspNetCoreRegistrationStubs, "PayHost", DataReference(), ValidationsReference(), lib.Reference);

		Assert.Empty(host.Errors);
		Assert.Contains(IdempotencyBehavior + "PayLib.Charge, int>(services)", host.Output);
		Assert.Contains("AddXIdempotencyKey<global::PayLib.Charge>" + KeyWith, host.Output);
		// The library's internal init accessor is out of the host's reach.
		Assert.Contains(IdempotencyBehavior + "PayLib.Locked>(services)", host.Output);
		Assert.DoesNotContain("AddXIdempotencyKey<global::PayLib.Locked>", host.Output);
	}

	[Fact] // A5: every form of key the setter is generated for, or not, and the generated code compiles
	public void IdempotencyKeySetter_FollowsTheKeyDeclaration()
	{
		const string source = Usings + AspNetCoreBehaviorStubs + """
			namespace Keys
			{
				public abstract record KeyedBase { public string IdempotencyKey { get; init; } = ""; }
				public sealed record FromBase : KeyedBase, IRequest, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork;

				public sealed record Mutable : IRequest, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
				{
					public string IdempotencyKey { get; set; } = "";
				}

				public sealed record Required : IRequest, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
				{
					public required string IdempotencyKey { get; init; }
				}

				public sealed class Explicit : IRequest, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
				{
					string IIdempotentRequest.IdempotencyKey => "explicit";
				}

				public abstract class VirtualKey { public virtual string IdempotencyKey { get; set; } = ""; }
				public sealed class Overriding : VirtualKey, IRequest, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
				{
					public override string IdempotencyKey => base.IdempotencyKey.Trim();
				}

				public abstract class StringKey { public string IdempotencyKey { get; set; } = ""; }
				public sealed class Hiding : StringKey, IRequest, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
				{
					public new System.Guid IdempotencyKey { get; set; }
				}

				public sealed class FromBaseHandler : IRequestHandler<FromBase> { public ValueTask HandleAsync(FromBase request, CancellationToken cancellationToken = default) => default; }
				public sealed class MutableHandler : IRequestHandler<Mutable> { public ValueTask HandleAsync(Mutable request, CancellationToken cancellationToken = default) => default; }
				public sealed class RequiredHandler : IRequestHandler<Required> { public ValueTask HandleAsync(Required request, CancellationToken cancellationToken = default) => default; }
				public sealed class ExplicitHandler : IRequestHandler<Explicit> { public ValueTask HandleAsync(Explicit request, CancellationToken cancellationToken = default) => default; }
				public sealed class OverridingHandler : IRequestHandler<Overriding> { public ValueTask HandleAsync(Overriding request, CancellationToken cancellationToken = default) => default; }
				public sealed class HidingHandler : IRequestHandler<Hiding> { public ValueTask HandleAsync(Hiding request, CancellationToken cancellationToken = default) => default; }
			}
			""";

		GeneratorRun run = Run(source, "Keys", DataReference());

		Assert.Empty(run.Errors);
		Assert.Contains("AddXIdempotencyKey<global::Keys.FromBase>" + KeyWith, run.Output);
		Assert.Contains("AddXIdempotencyKey<global::Keys.Mutable>" + KeySet, run.Output);
		Assert.Contains("AddXIdempotencyKey<global::Keys.Required>" + KeyWith, run.Output);
		Assert.DoesNotContain("AddXIdempotencyKey<global::Keys.Explicit>", run.Output);
		// A getter-only override keeps the setter it overrides.
		Assert.Contains("AddXIdempotencyKey<global::Keys.Overriding>" + KeySet, run.Output);
		// A key hiding the base one is the key C# binds to: a Guid has no string setter.
		Assert.DoesNotContain("AddXIdempotencyKey<global::Keys.Hiding>", run.Output);
		foreach (string request in new[] { "FromBase", "Mutable", "Required", "Explicit", "Overriding", "Hiding" })
		{
			Assert.Contains(IdempotencyBehavior + "Keys." + request + ">(services)", run.Output);
		}
	}

	[Fact] // A5: a type with two shapes gets one setter, and one XHG007 without a unit of work
	public void IdempotentRequestWithTwoShapes_IsReportedAndKeyedOnce()
	{
		const string source = Usings + AspNetCoreBehaviorStubs + """
			namespace Shaped
			{
				public sealed record Both : IRequest, IRequest<int>, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
				{
					public string IdempotencyKey { get; init; } = "";
				}

				public sealed record Loose : IRequest, IRequest<int>, IIdempotentRequest
				{
					public string IdempotencyKey { get; init; } = "";
				}

				public sealed class BothHandler : IRequestHandler<Both>, IRequestHandler<Both, int>
				{
					public ValueTask HandleAsync(Both request, CancellationToken cancellationToken = default) => default;
					ValueTask<int> IRequestHandler<Both, int>.HandleAsync(Both request, CancellationToken cancellationToken) => new(1);
				}

				public sealed class LooseHandler : IRequestHandler<Loose>, IRequestHandler<Loose, int>
				{
					public ValueTask HandleAsync(Loose request, CancellationToken cancellationToken = default) => default;
					ValueTask<int> IRequestHandler<Loose, int>.HandleAsync(Loose request, CancellationToken cancellationToken) => new(1);
				}
			}
			""";

		GeneratorRun run = Run(source, "Shaped", DataReference());

		Assert.Contains(IdempotencyBehavior + "Shaped.Both>(services)", run.Output);
		Assert.Contains(IdempotencyBehavior + "Shaped.Both, int>(services)", run.Output);
		Assert.Equal(1, Occurrences(run.Output, "AddXIdempotencyKey<global::Shaped.Both>"));
		Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG007");
		Assert.DoesNotContain(run.Errors, diagnostic => diagnostic.Id != "XHG007");
	}

	[Fact] // A1, A5: a library request the host handles too is closed once
	public void Host_ClosesALibraryRequestItAlsoHandles_Once()
	{
		const string library = Usings + """
			namespace BothLib
			{
				public sealed record Charge : IRequest<int>, IIdempotentRequest, System.Data.IRequiresDataUnitOfWork
				{
					public string IdempotencyKey { get; init; } = "";
				}

				public sealed class ChargeHandler : IRequestHandler<Charge, int> { public ValueTask<int> HandleAsync(Charge request, CancellationToken cancellationToken = default) => new(1); }
			}
			""";

		GeneratorRun lib = Run(library, "BothLib", DataReference());
		GeneratorRun host = Run(
			Usings + AspNetCoreRegistrationStubs + """
				namespace BothHost
				{
					public sealed class HostChargeHandler : IRequestHandler<BothLib.Charge, int> { public ValueTask<int> HandleAsync(BothLib.Charge request, CancellationToken cancellationToken = default) => new(2); }
				}
				""",
			"BothHost",
			DataReference(),
			ValidationsReference(),
			lib.Reference);

		Assert.Empty(host.Errors);
		Assert.Equal(1, Occurrences(host.Output, IdempotencyBehavior + "BothLib.Charge, int>(services)"));
		Assert.Equal(1, Occurrences(host.Output, "AddXIdempotencyKey<global::BothLib.Charge>" + KeyWith));
	}

	private static bool Mentions(Diagnostic diagnostic, string text) =>
		diagnostic.GetMessage().Contains(text, StringComparison.Ordinal);

	private static int Occurrences(string text, string value) =>
		text.Split(value, StringSplitOptions.None).Length - 1;

	[Fact] // a library bound only through an extern alias cannot be named with global:: by the generated code
	public void Host_SkipsALibraryBoundThroughAnExternAlias()
	{
		const string library = Usings + """
			namespace AliasedLib
			{
				public sealed record Ship : IRequest, System.Data.IRequiresDataUnitOfWork;
				public sealed class ShipHandler : IRequestHandler<Ship> { public ValueTask HandleAsync(Ship request, CancellationToken cancellationToken = default) => default; }
			}
			""";

		GeneratorRun lib = Run(library, "AliasedLib", DataReference());
		GeneratorRun host = Run(Usings + AspNetCoreBehaviorStubs, "AliasHost", DataReference(), lib.Reference.WithAliases(["other"]));

		Assert.Empty(host.Errors);
		Assert.Empty(host.Result.GeneratedTrees);
	}

	[Fact]
	public void ValidationAndUnitOfWork_NotEmitted_WithoutAspNetCoreNet()
	{
		const string source = Usings + """
			namespace System.ComponentModel.DataAnnotations { public interface IRequiresValidation { } }
			namespace Marked3
			{
				public sealed record Both : IRequest<int>, System.ComponentModel.DataAnnotations.IRequiresValidation;
				public sealed class BothHandler : IRequestHandler<Both, int> { public ValueTask<int> HandleAsync(Both request, CancellationToken cancellationToken = default) => new(1); }
			}
			""";

		GeneratorRun run = Run(source, "Marked3");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain("AddXValidationBehavior", run.Output);
	}

	[Fact]
	public void ExcludedHandler_IsNotRegistered()
	{
		GeneratorRun run = Run(EveryShape + """

			public sealed class ExcludeFromRegistrationAttribute : System.Attribute;

			public sealed record Hidden : IRequest;

			[ExcludeFromRegistration]
			public sealed class HiddenHandler : IRequestHandler<Hidden>
			{
				public ValueTask HandleAsync(Hidden request, CancellationToken cancellationToken = default) => default;
			}
			""", "Shapes");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain("global::Shapes.HiddenHandler", run.Output);
		Assert.Contains("global::Shapes.CommandHandler", run.Output);
	}

	private static MetadataReference DataReference() =>
		MetadataReference.CreateFromFile(typeof(System.Data.IRequiresDataUnitOfWork).Assembly.Location);

	private static MetadataReference ValidationsReference() =>
		MetadataReference.CreateFromFile(typeof(System.ComponentModel.DataAnnotations.IRequiresValidation).Assembly.Location);

	[Fact]
	public void BuiltIns_EmittedClosed_PerMarker()
	{
		const string source = Usings + """
			namespace Marked;

			public sealed record Plain : IRequest<string>;
			public sealed record Secured : IRequest<string>, IAuthorizedRequest;
			public sealed record Cached : IRequest<int>, ICacheableRequest { public string CacheKey => "c"; }
			public sealed record Command : IRequest, ICacheableRequest, IAuthorizedRequest { public string CacheKey => "x"; }
			public sealed record Numbers : IStreamRequest<int>, IAuthorizedRequest;
			public sealed record Pages : IStreamPagedRequest<int>;

			public sealed class PlainHandler : IRequestHandler<Plain, string> { public ValueTask<string> HandleAsync(Plain request, CancellationToken cancellationToken = default) => new("p"); }
			public sealed class SecuredHandler : IRequestHandler<Secured, string> { public ValueTask<string> HandleAsync(Secured request, CancellationToken cancellationToken = default) => new("s"); }
			public sealed class CachedHandler : IRequestHandler<Cached, int> { public ValueTask<int> HandleAsync(Cached request, CancellationToken cancellationToken = default) => new(1); }
			public sealed class PlainFailure : IRequestHandlerException<Plain, string> { public ValueTask<string> HandleAsync(Plain request, Exception exception, CancellationToken cancellationToken = default) => new("f"); }
			public sealed class CommandHandler : IRequestHandler<Command> { public ValueTask HandleAsync(Command request, CancellationToken cancellationToken = default) => default; }
			public sealed class NumbersHandler : IStreamRequestHandler<Numbers, int>
			{
				public async IAsyncEnumerable<int> HandleAsync(Numbers request, [EnumeratorCancellation] CancellationToken cancellationToken = default) { await Task.Yield(); yield return 1; }
			}
			public sealed class PagesHandler : IStreamPagedRequestHandler<Pages, int>
			{
				public IAsyncPagedEnumerable<int> HandleAsync(Pages request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
			}
			""";

		GeneratorRun run = Run(source, "Marked");

		Assert.Empty(run.Errors);
		Assert.Contains("AddXAuthorizationBehavior<global::Marked.Secured, string>(services)", run.Output);
		Assert.Contains("AddXAuthorizationBehavior<global::Marked.Command>(services)", run.Output);
		Assert.Contains("AddXStreamAuthorizationBehavior<global::Marked.Numbers, int>(services)", run.Output);
		Assert.DoesNotContain("AddXAuthorizationBehavior<global::Marked.Plain", run.Output);
		Assert.Contains("AddXCachingBehavior<global::Marked.Cached, int>(services)", run.Output);
		Assert.Contains("AddXCachingBehavior<global::Marked.Command>(services)", run.Output);
		Assert.DoesNotContain("AddXCachingBehavior<global::Marked.Plain", run.Output);
		Assert.Contains(
			"AddXRequestHandlerException<global::Marked.Plain, string, global::Marked.PlainFailure>(services)",
			run.Output);
		Assert.DoesNotContain("ExceptionBehavior", run.Output); // registered with each exception handler
	}

	[Fact]
	public void PrivateNestedHandler_IsSkippedWithXHG001()
	{
		const string source = Usings + """
			namespace Hidden;

			public sealed record Ping : IRequest<string>;

			public static class Container
			{
				private sealed class PingHandler : IRequestHandler<Ping, string>
				{
					public ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("p");
				}
			}

			public sealed class VisibleBehavior : IPipelineBehavior<Ping, string>
			{
				public ValueTask<string> HandleAsync(Ping request, RequestHandler<string> next, CancellationToken cancellationToken = default) => next();
			}
			""";

		GeneratorRun run = Run(source, "Hidden");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain("PingHandler", run.Output);
		Diagnostic skipped = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG001");
		Assert.Equal(DiagnosticSeverity.Warning, skipped.Severity);
		Assert.NotEqual(Location.None, skipped.Location);
		// A #pragma warning disable suppresses a generator warning only when its location is in a syntax tree of the compilation.
		Assert.Contains(skipped.Location.SourceTree, run.Compilation.SyntaxTrees);
	}

	[Fact] // a handler nested in a generic type is reported
	public void HandlerNestedInAGenericType_IsSkippedWithXHG001()
	{
		const string source = Usings + """
			namespace Generic;

			public sealed record Ping : IRequest<string>;

			public sealed class Outer<T>
			{
				public sealed class PingHandler : IRequestHandler<Ping, string>
				{
					public ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("p");
				}
			}
			""";

		GeneratorRun run = Run(source, "Generic");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain(run.Result.GeneratedTrees, tree => tree.ToString().Contains("PingHandler", StringComparison.Ordinal));
		Diagnostic skipped = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG001");
		Assert.Contains("PingHandler", skipped.GetMessage(), StringComparison.Ordinal);
		Assert.Contains("generic type", skipped.GetMessage(), StringComparison.Ordinal);
		Assert.Contains(skipped.Location.SourceTree, run.Compilation.SyntaxTrees);
	}

	[Fact] // an open behavior named by a keyword is written escaped
	public void OpenBehaviorNamedByAKeyword_IsEscaped()
	{
		const string source = Usings + """
			namespace Keywords;

			public sealed record Text : IRequest<string>;

			public sealed class TextHandler : IRequestHandler<Text, string>
			{
				public ValueTask<string> HandleAsync(Text request, CancellationToken cancellationToken = default) => new("t");
			}

			public sealed class @struct<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>
			{
				public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
			}
			""";

		GeneratorRun run = Run(source, "Keywords");

		Assert.Empty(run.Errors);
		Assert.Contains("global::Keywords.@struct<global::Keywords.Text, string>", run.Output);
	}

	[Fact] // int? does not satisfy a struct constraint; notnull rejects a nullable argument
	public void OpenBehaviorConstraints_RejectNullableArguments()
	{
		const string source = Usings + """
			namespace Constraints;

			public sealed record Plain : IRequest<int>;
			public sealed record Count : IRequest<int?>;
			public sealed record Name : IRequest<string?>;

			public sealed class PlainHandler : IRequestHandler<Plain, int>
			{
				public ValueTask<int> HandleAsync(Plain request, CancellationToken cancellationToken = default) => new(1);
			}

			public sealed class CountHandler : IRequestHandler<Count, int?>
			{
				public ValueTask<int?> HandleAsync(Count request, CancellationToken cancellationToken = default) => new((int?)null);
			}

			public sealed class NameHandler : IRequestHandler<Name, string?>
			{
				public ValueTask<string?> HandleAsync(Name request, CancellationToken cancellationToken = default) => new((string?)null);
			}

			public sealed class ValueOnly<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>
				where TResponse : struct
			{
				public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
			}

			public sealed class NotNullOnly<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>
				where TResponse : notnull
			{
				public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
			}
			""";

		GeneratorRun run = Run(source, "Constraints");

		Assert.Empty(run.Errors);
		Assert.Contains("global::Constraints.ValueOnly<global::Constraints.Plain, int>", run.Output);
		Assert.Contains("global::Constraints.NotNullOnly<global::Constraints.Plain, int>", run.Output);
		Assert.DoesNotContain("ValueOnly<global::Constraints.Count", run.Output);
		Assert.DoesNotContain("NotNullOnly<global::Constraints.Count", run.Output);
		Assert.DoesNotContain("NotNullOnly<global::Constraints.Name", run.Output);
		Assert.DoesNotContain(run.Diagnostics, diagnostic => diagnostic.Id == "CS8714");
	}

	[Fact] // My.App and MyApp both generate MyAppHandlerRegistrations
	public void ReferencedAssemblyWithTheSameIdentifier_ReportsXGN001()
	{
		const string source = Usings + """
			namespace Twin;

			public sealed record Ping : IRequest<string>;

			public sealed class PingHandler : IRequestHandler<Ping, string>
			{
				public ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("p");
			}
			""";
		MetadataReference library = Run(source, "Twin.App").Reference;

		GeneratorRun app = Run(source.Replace("namespace Twin;", "namespace Other;", StringComparison.Ordinal), "TwinApp", library);

		Diagnostic collision = Assert.Single(app.Result.Diagnostics, diagnostic => diagnostic.Id == "XGN001");
		Assert.Contains("Twin.App", collision.GetMessage(), StringComparison.Ordinal);
		Assert.Contains("TwinAppHandlerRegistrations", collision.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // new() over a request with required members does not compile (CS9040), as for event consumers (E1-6)
	public void OpenBehaviorNewConstraint_SkipsARequestWithRequiredMembers()
	{
		const string source = Usings + """
			namespace Required;

			public sealed record Plain : IRequest<int>;
			public sealed record Tagged : IRequest<int> { public required string Tag { get; init; } }

			public sealed class PlainHandler : IRequestHandler<Plain, int>
			{
				public ValueTask<int> HandleAsync(Plain request, CancellationToken cancellationToken = default) => new(1);
			}

			public sealed class TaggedHandler : IRequestHandler<Tagged, int>
			{
				public ValueTask<int> HandleAsync(Tagged request, CancellationToken cancellationToken = default) => new(2);
			}

			public sealed class Fresh<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>, new()
			{
				public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
			}
			""";

		GeneratorRun run = Run(source, "Required");

		Assert.Empty(run.Errors);
		Assert.Contains("global::Required.Fresh<global::Required.Plain, int>", run.Output);
		Assert.DoesNotContain("global::Required.Fresh<global::Required.Tagged, int>", run.Output);
	}

	[Fact] // [Obsolete]/[Experimental] handlers and requests: the registration disables their ids
	public void ObsoleteAndExperimentalTypes_AreRegisteredWithTheirIdsSuppressed()
	{
		const string source = Usings + """
			namespace Deprecated;

			[Obsolete("v2")]
			public sealed record OldQuery : IRequest<string>;

			[Obsolete("v2", DiagnosticId = "XPOBS10")]
			public sealed class OldQueryHandler : IRequestHandler<OldQuery, string>
			{
				public ValueTask<string> HandleAsync(OldQuery request, CancellationToken cancellationToken = default) => new("o");
			}

			public sealed record Ping : IRequest<string>;

			[System.Diagnostics.CodeAnalysis.Experimental("XPEXP10")]
			public sealed class PreviewPingHandler : IRequestHandler<Ping, string>
			{
				public ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("p");
			}

			public sealed class Logging<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>
			{
				public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
			}
			""";

		GeneratorRun run = Run(source, "Deprecated");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain(run.Diagnostics, diagnostic =>
			diagnostic.Severity >= DiagnosticSeverity.Warning
			&& diagnostic.Location.SourceTree is { } tree
			&& run.Result.GeneratedTrees.Contains(tree));
		Assert.Contains("global::Deprecated.OldQueryHandler", run.Output);
		Assert.Contains("global::Deprecated.PreviewPingHandler", run.Output);
		Assert.Contains("global::Deprecated.Logging<global::Deprecated.OldQuery, string>", run.Output);
	}

	[Fact] // an error-form [Obsolete] (CS0619) cannot be suppressed: the type is reported, not written
	public void ErrorFormObsoleteHandler_IsSkippedWithXHG001()
	{
		const string source = Usings + """
			namespace Gone;

			public sealed record Ping : IRequest<string>;

			[Obsolete("gone", true)]
			public sealed class PingHandler : IRequestHandler<Ping, string>
			{
				public ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("p");
			}
			""";

		GeneratorRun run = Run(source, "Gone");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain(run.Result.GeneratedTrees, tree => tree.ToString().Contains("PingHandler", StringComparison.Ordinal));
		Diagnostic skipped = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG001");
		Assert.Contains("[Obsolete] as an error", skipped.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // type constraints and unmanaged against nullable or managed arguments
	public void OpenBehaviorConstraints_HonourTypeConstraintNullabilityAndUnmanaged()
	{
		const string source = Usings + """
			namespace Strict;

			public sealed record Plain : IRequest<int>;
			public sealed record Name : IRequest<string?>;
			public readonly record struct Holder(string Value);
			public sealed record Held : IRequest<Holder>;

			public sealed class PlainHandler : IRequestHandler<Plain, int>
			{
				public ValueTask<int> HandleAsync(Plain request, CancellationToken cancellationToken = default) => new(1);
			}

			public sealed class NameHandler : IRequestHandler<Name, string?>
			{
				public ValueTask<string?> HandleAsync(Name request, CancellationToken cancellationToken = default) => new((string?)null);
			}

			public sealed class HeldHandler : IRequestHandler<Held, Holder>
			{
				public ValueTask<Holder> HandleAsync(Held request, CancellationToken cancellationToken = default) => new(new Holder("h"));
			}

			public sealed class Comparable<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>
				where TResponse : IComparable
			{
				public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
			}

			public sealed class MaybeComparable<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>
				where TResponse : IComparable?
			{
				public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
			}

			public sealed class Blittable<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>
				where TResponse : unmanaged
			{
				public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
			}
			""";

		GeneratorRun run = Run(source, "Strict");

		Assert.Empty(run.Errors);
		Assert.Contains("global::Strict.Comparable<global::Strict.Plain, int>", run.Output);
		Assert.DoesNotContain("Comparable<global::Strict.Name", run.Output.Replace("MaybeComparable", "Maybe", StringComparison.Ordinal));
		Assert.Contains("global::Strict.MaybeComparable<global::Strict.Name, string?>", run.Output);
		Assert.Contains("global::Strict.Blittable<global::Strict.Plain, int>", run.Output);
		Assert.DoesNotContain("Blittable<global::Strict.Held", run.Output);
		Assert.DoesNotContain(run.Diagnostics, diagnostic => diagnostic.Id is "CS8631" or "CS8377");
	}

	[Fact]
	public void PrivateNestedRequest_IsNeverReferenced()
	{
		const string source = Usings + """
			namespace Nested;

			public sealed record Visible : IRequest<string>;

			public sealed class VisibleHandler : IRequestHandler<Visible, string>
			{
				public ValueTask<string> HandleAsync(Visible request, CancellationToken cancellationToken = default) => new("v");
			}

			public class Tests
			{
				private sealed record Ping : IRequest<string>;

				private sealed class PingHandler : IRequestHandler<Ping, string>
				{
					public ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("p");
				}
			}
			""";

		GeneratorRun run = Run(source, "Nested");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain("Tests.Ping", run.Output);
		Assert.Contains(
			"AddXRequestHandler<global::Nested.Visible, string, global::Nested.VisibleHandler>(services)",
			run.Output);
		Diagnostic skipped = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG001");
		Assert.Contains("PingHandler", skipped.GetMessage(), StringComparison.Ordinal);
		Assert.Contains("make it internal or public", skipped.GetMessage(), StringComparison.Ordinal);
	}

	[Fact] // hidden by its request, the handler is told so (not "make it internal or public")
	public void HandlerOfAnErrorFormObsoleteRequest_IsSkippedWithXHG001NamingTheRequest()
	{
		const string source = Usings + """
			namespace GoneRequest;

			[Obsolete("gone", true)]
			public sealed record Gone : IRequest<string>;

			[Obsolete("old")]
			public sealed class GoneHandler : IRequestHandler<Gone, string>
			{
				public ValueTask<string> HandleAsync(Gone request, CancellationToken cancellationToken = default) => new("g");
			}
			""";

		GeneratorRun run = Run(source, "GoneRequest");

		Assert.Empty(run.Errors);
		Diagnostic skipped = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG001");
		Assert.Contains("GoneHandler", skipped.GetMessage(), StringComparison.Ordinal);
		Assert.Contains("request or response type", skipped.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public void PartialHandler_WithTheBaseListOnALaterPart_IsRegistered()
	{
		const string source = Usings + """
			namespace Partial;

			public sealed record Ping : IRequest<string>;

			public sealed partial class PingHandler
			{
			}

			public sealed partial class PingHandler : IRequestHandler<Ping, string>
			{
				public ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("p");
			}
			""";

		GeneratorRun run = Run(source, "Partial");

		Assert.Empty(run.Errors);
		Assert.Single(System.Text.RegularExpressions.Regex.Matches(run.Output, System.Text.RegularExpressions.Regex.Escape("global::Partial.PingHandler>(services)")));
	}

	[Fact]
	public void AbstractHandler_IsSkipped()
	{
		const string source = Usings + """
			namespace Abstract;

			public sealed record Ping : IRequest<string>;

			public abstract class PingHandlerBase : IRequestHandler<Ping, string>
			{
				public abstract ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default);
			}

			public sealed class PingHandler : PingHandlerBase
			{
				public override ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("p");
			}
			""";

		GeneratorRun run = Run(source, "Abstract");

		Assert.Empty(run.Errors);
		Assert.Contains("global::Abstract.PingHandler>(services)", run.Output);
		Assert.DoesNotContain("PingHandlerBase", run.Output);
	}

	[Fact]
	public void BehaviorWithoutLocalHandler_IsRegistered()
	{
		const string source = Usings + """
			namespace Remote;

			public sealed record Ping : IRequest<string>;

			public sealed class PingBehavior : IPipelineBehavior<Ping, string>
			{
				public ValueTask<string> HandleAsync(Ping request, RequestHandler<string> next, CancellationToken cancellationToken = default) => next();
			}
			""";

		GeneratorRun run = Run(source, "Remote");

		Assert.Empty(run.Errors);
		Assert.Contains("AddXPipelineBehavior<global::Remote.Ping, string, global::Remote.PingBehavior>(services)", run.Output);
		Diagnostic info = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XHG003");
		Assert.Equal(DiagnosticSeverity.Info, info.Severity);
	}

	[Fact]
	public void NoHandlerTypes_EmitsNothingAndReportsNothing()
	{
		GeneratorRun run = Run("public class MyClass { }", "Empty");

		Assert.Empty(run.Result.GeneratedTrees);
		Assert.Empty(run.Result.Diagnostics);
	}

	[Fact]
	public void GeneratedRegistration_RegistersEveryShapeAndClosesOpenBehaviors()
	{
		string source = EveryShape + """

			public sealed class Logging<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
				where TRequest : class, IRequest<TResponse>
			{
				public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
			}
			""";
		GeneratorRun run = Run(source, "Parity");
		Assert.Empty(run.Errors);
		Assembly assembly = Load(run.Compilation);
		Type Shape(string name) => assembly.GetType($"Shapes.{name}", throwOnError: true)!;
		Type command = Shape("Command"), query = Shape("Query"), numbers = Shape("Numbers"), pages = Shape("Pages");

		var generated = new ServiceCollection();
		assembly.GetType("System.Handlers.Generated.ParityHandlerRegistrations", throwOnError: true)!
			.GetMethod("AddXParityHandlers")!
			.Invoke(null, [generated]);

		(Type Service, Type Implementation)[] expected =
		[
			(typeof(IRequestHandler<>).MakeGenericType(command), Shape("CommandHandler")),
			(typeof(IRequestHandler<,>).MakeGenericType(query, typeof(string)), Shape("QueryHandler")),
			(typeof(IStreamRequestHandler<,>).MakeGenericType(numbers, typeof(int)), Shape("NumbersHandler")),
			(typeof(IStreamPagedRequestHandler<,>).MakeGenericType(pages, typeof(int)), Shape("PagesHandler")),
			(typeof(IPipelineBehavior<>).MakeGenericType(command), Shape("CommandBehavior")),
			(typeof(IPipelineBehavior<,>).MakeGenericType(query, typeof(string)), Shape("QueryBehavior")),
			(typeof(IStreamPipelineBehavior<,>).MakeGenericType(numbers, typeof(int)), Shape("NumbersBehavior")),
			(typeof(IStreamPagedPipelineBehavior<,>).MakeGenericType(pages, typeof(int)), Shape("PagesBehavior")),
			(typeof(IPipelinePreBehavior<>).MakeGenericType(query), Shape("QueryPre")),
			(typeof(IPipelinePreBehavior<>).MakeGenericType(numbers), Shape("NumbersPre")),
			(typeof(IPipelinePreBehavior<>).MakeGenericType(pages), Shape("PagesPre")),
			(typeof(IPipelinePostBehavior<>).MakeGenericType(command), Shape("CommandPost")),
			(typeof(IPipelinePostBehavior<,>).MakeGenericType(query, typeof(string)), Shape("QueryPost")),
			(typeof(IStreamPipelinePostBehavior<,>).MakeGenericType(numbers, typeof(int)), Shape("NumbersPost")),
			(typeof(IStreamPagedPipelinePostBehavior<,>).MakeGenericType(pages, typeof(int)), Shape("PagesPost")),
			(typeof(IRequestHandlerException<>).MakeGenericType(command), Shape("CommandFailure")),
			(typeof(IRequestHandlerException<,>).MakeGenericType(query, typeof(string)), Shape("QueryFailure")),
			(typeof(IRequestHandlerException<,>).MakeGenericType(numbers, typeof(int)), Shape("NumbersFailure")),
			(typeof(IRequestHandlerException<,>).MakeGenericType(pages, typeof(int)), Shape("PagesFailure")),
			(typeof(IPipelineBehavior<,>).MakeGenericType(query, typeof(string)), Shape("Logging`2").MakeGenericType(query, typeof(string))),
		];

		static string Key((Type Service, Type Implementation) pair) => pair.Service + " -> " + pair.Implementation;
		Assert.Equal(
			expected.Select(Key).Order(StringComparer.Ordinal),
			generated
				.Where(descriptor => descriptor.ImplementationType?.Assembly == assembly)
				.Select(descriptor => Key((descriptor.ServiceType, descriptor.ImplementationType!)))
				.Order(StringComparer.Ordinal));
		Assert.DoesNotContain(generated, descriptor => descriptor.ServiceType.ContainsGenericParameters);
	}

	private static Assembly Load(Compilation compilation)
	{
		using var stream = new MemoryStream();
		Microsoft.CodeAnalysis.Emit.EmitResult emitted = compilation.Emit(stream);
		Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
		return Assembly.Load(stream.ToArray());
	}

	[Fact]
	public void HandlerGenerator_WithoutContracts_EmitsNothing()
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			"NoHandlers",
			[CSharpSyntaxTree.ParseText("""
				namespace Other
				{
					public interface IRequestHandler<TRequest> { }
					public sealed class Ping { }
					public sealed class PingHandler : IRequestHandler<Ping> { }
				}
				""")],
			[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			[new HandlerSourceGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

		GeneratorRunResult result = driver.RunGenerators(compilation).GetRunResult().Results[0];

		Assert.Empty(result.GeneratedSources);
		Assert.False(result.TrackedSteps.ContainsKey("HandlerTypes"), "the handler syntax step ran without the contracts");
	}

	[Fact]
	public void ContractsAssembly_GetsNothing()
	{
		// The assembly that declares the handler contracts (Xpandables.Handlers itself) declares open built-in behaviors
		// and may declare requests: none of it is registered, and nothing is reported.
		CSharpCompilation compilation = CSharpCompilation.Create(
			"Contracts",
			[CSharpSyntaxTree.ParseText("""
				using System.Threading;
				using System.Threading.Tasks;

				namespace System.Handlers
				{
					public interface IRequest<TResponse> { }
					public interface IRequestHandler<TRequest> { }
					public interface IRequestHandler<TRequest, TResponse> where TRequest : class, IRequest<TResponse>
					{
						ValueTask<TResponse> HandleAsync(TRequest request, CancellationToken cancellationToken = default);
					}
					public delegate ValueTask<TResponse> RequestHandler<TResponse>();
					public interface IPipelineBehavior<TRequest, TResponse> where TRequest : class, IRequest<TResponse>
					{
						ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default);
					}
					public sealed class ExceptionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
						where TRequest : class, IRequest<TResponse>
					{
						public ValueTask<TResponse> HandleAsync(TRequest request, RequestHandler<TResponse> next, CancellationToken cancellationToken = default) => next();
					}
					public sealed record Ping : IRequest<string>;
					public sealed class PingHandler : IRequestHandler<Ping, string>
					{
						public ValueTask<string> HandleAsync(Ping request, CancellationToken cancellationToken = default) => new("pong");
					}
				}
				""")],
			[MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

		GeneratorRunResult result = CSharpGeneratorDriver.Create(new HandlerSourceGenerator())
			.RunGenerators(compilation).GetRunResult().Results[0];

		Assert.Empty(result.GeneratedSources);
		Assert.Empty(result.Diagnostics);
	}

	private sealed record GeneratorRun(Compilation Compilation, GeneratorDriverRunResult Result)
	{
		public string Output => Result.GeneratedTrees.Single().GetText().ToString();

		public string HintName => Result.Results.Single().GeneratedSources.Single().HintName;

		public IReadOnlyList<Diagnostic> Diagnostics =>
			[.. Result.Diagnostics, .. Compilation.GetDiagnostics()];

		public IReadOnlyList<Diagnostic> Errors =>
			[.. Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];

		public MetadataReference Reference => Compilation.ToMetadataReference();
	}

	private static GeneratorRun Run(string source, string assemblyName, params MetadataReference[] references) =>
		Generate(Compile(source, assemblyName, OutputKind.DynamicallyLinkedLibrary, references));

	private static GeneratorRun RunApplication(
		string source,
		string assemblyName,
		params MetadataReference[] references) =>
		Generate(Compile(source, assemblyName, OutputKind.ConsoleApplication, references));

	private static GeneratorRun Generate(CSharpCompilation compilation)
	{
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new HandlerSourceGenerator())
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
		return new GeneratorRun(output, driver.GetRunResult());
	}

	private static CSharpCompilation Compile(
		string source,
		string assemblyName,
		OutputKind outputKind,
		params MetadataReference[] references) =>
		Compile([CSharpSyntaxTree.ParseText(source)], assemblyName, outputKind, references);

	private static CSharpCompilation Compile(
		SyntaxTree[] trees,
		string assemblyName,
		OutputKind outputKind,
		params MetadataReference[] references) =>
		CSharpCompilation.Create(
			assemblyName,
			trees,
			[.. GetReferences(), .. references],
			new CSharpCompilationOptions(outputKind, nullableContextOptions: NullableContextOptions.Enable));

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
		Add(typeof(IRequestHandler<,>).Assembly.Location);
		Add(typeof(IAsyncPagedEnumerable<>).Assembly.Location);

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
