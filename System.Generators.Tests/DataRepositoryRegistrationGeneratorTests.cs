namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public sealed class DataRepositoryRegistrationGeneratorTests
{
	private const string Usings = """
		using System.Data;

		""";

	[Fact]
	public void SealedRepository_IsRegisteredUnderEachRepositoryInterface()
	{
		(string output, IReadOnlyList<Diagnostic> errors) = Run(Usings + """
			namespace App;

			public sealed class Order { public int Id { get; set; } }

			public interface IOrderRepository : IDataRepository<Order> { }

			public sealed class OrderRepository(IDataConnectionScope scope, IDataSqlServiceAccessor accessor)
				: DataRepository<Order>(scope, accessor), IOrderRepository;
			""");

		Assert.Empty(errors);
		Assert.Contains("internal static class GeneratedDataRepositoryRegistrationExtensions", output);
		Assert.Contains("AddXDataRepositoriesGenerated(this global::Microsoft.Extensions.DependencyInjection.IServiceCollection services, global::Microsoft.Extensions.DependencyInjection.ServiceLifetime lifetime = global::Microsoft.Extensions.DependencyInjection.ServiceLifetime.Scoped)", output);
		Assert.Contains("new global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor(typeof(global::App.IOrderRepository), static provider => global::Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<global::App.OrderRepository>(provider), lifetime)", output);
		Assert.Contains("new global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor(typeof(global::System.Data.IDataRepository<global::App.Order>), static provider => global::Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<global::App.OrderRepository>(provider), lifetime)", output);
		Assert.DoesNotContain("typeof(global::System.Data.IDataRepository),", output);
		Assert.DoesNotMatch(@"(?<!\r)\n", output); // CRLF
	}

	[Fact]
	public void AbstractOrGenericOrOpen_AreSkipped()
	{
		(string output, _) = Run(Usings + """
			namespace App;

			public sealed class Order { public int Id { get; set; } }

			public abstract class BaseRepository(IDataConnectionScope scope, IDataSqlServiceAccessor accessor)
				: DataRepository<Order>(scope, accessor);

			public sealed class GenericRepository<T>(IDataConnectionScope scope, IDataSqlServiceAccessor accessor)
				: DataRepository<T>(scope, accessor) where T : class;

			public class OpenRepository(IDataConnectionScope scope, IDataSqlServiceAccessor accessor)
				: DataRepository<Order>(scope, accessor);
			""");

		Assert.Empty(output);
	}

	[Fact]
	public void NoRepositories_EmitsNothing()
	{
		(string output, _) = Run(Usings + "namespace App; public sealed class Plain { }");

		Assert.Empty(output);
	}

	[Fact] // the step is tracked, so its caching is checked
	public void UnrelatedEdit_KeepsTheRepositoriesCached()
	{
		CSharpCompilation compilation = Compile(Usings + """
			namespace App;

			public sealed class Order { public int Id { get; set; } }

			public sealed class OrderRepository(IDataConnectionScope scope, IDataSqlServiceAccessor accessor)
				: DataRepository<Order>(scope, accessor);
			""");
		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			[new DataRepositoryRegistrationGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
		driver = driver.RunGenerators(compilation);

		GeneratorRunResult result = driver
			.RunGenerators(compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("namespace Other { public sealed class Unrelated { } }")))
			.GetRunResult().Results[0];

		IncrementalGeneratorRunStep[] steps = [.. result.TrackedSteps["DataRepositoryTypes"], .. result.TrackedOutputSteps.SelectMany(step => step.Value)];
		Assert.NotEmpty(steps);
		Assert.All(
			steps.SelectMany(step => step.Outputs),
			output => Assert.True(
				output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
				$"step output was {output.Reason}"));
	}

	[Fact] // an [Experimental] repository: the registration disables its id; an error-form [Obsolete] one is skipped
	public void ExperimentalRepository_Registers_ErrorObsoleteRepository_IsSkipped()
	{
		(string output, IReadOnlyList<Diagnostic> errors) = Run("#pragma warning disable XPX001\n" + Usings + """
			namespace App;

			public sealed class Order { public int Id { get; set; } }

			public interface IOrderRepository : IDataRepository<Order> { }

			public interface IOldRepository : IDataRepository<Order> { }

			[System.Diagnostics.CodeAnalysis.Experimental("XPX001")]
			public sealed class OrderRepository(IDataConnectionScope scope, IDataSqlServiceAccessor accessor)
				: DataRepository<Order>(scope, accessor), IOrderRepository;

			[System.Obsolete("gone", true)]
			public sealed class OldRepository(IDataConnectionScope scope, IDataSqlServiceAccessor accessor)
				: DataRepository<Order>(scope, accessor), IOldRepository;
			""");

		Assert.Empty(errors);
		Assert.Contains("#pragma warning disable XPX001", output, StringComparison.Ordinal);
		Assert.Contains("typeof(global::App.OrderRepository)", output, StringComparison.Ordinal);
		Assert.DoesNotContain("OldRepository)", output, StringComparison.Ordinal);
	}

	[Fact] // an interface generated code cannot reference, or one [Obsolete] as an error, is not registered
	public void InaccessibleOrErrorObsoleteInterface_IsNotRegistered()
	{
		(string output, IReadOnlyList<Diagnostic> errors) = Run("#pragma warning disable CS0619\n" + Usings + """
			namespace App;

			public sealed class Order { public int Id { get; set; } }

			public interface IOrderRepository : IDataRepository<Order> { }

			[System.Obsolete("gone", true)]
			public interface IGoneRepository : IDataRepository<Order> { }

			public class Outer
			{
				private interface IHidden : IDataRepository<Order> { }

				public sealed class Repo(IDataConnectionScope scope, IDataSqlServiceAccessor accessor)
					: DataRepository<Order>(scope, accessor), IOrderRepository, IGoneRepository, IHidden;
			}
			""");

		Assert.DoesNotContain(errors, error => error.Id != "CS0619");
		Assert.Contains("typeof(global::App.IOrderRepository)", output, StringComparison.Ordinal);
		Assert.DoesNotContain("IGoneRepository)", output, StringComparison.Ordinal);
		Assert.DoesNotContain("IHidden)", output, StringComparison.Ordinal);
	}

	[Fact]
	public void ExcludedRepository_IsNotRegistered()
	{
		(string output, IReadOnlyList<Diagnostic> errors) = Run(Usings + """
			namespace App;

			public sealed class ExcludeFromRegistrationAttribute : System.Attribute;

			public sealed class Order { public int Id { get; set; } }

			public interface IOrderRepository : IDataRepository<Order> { }

			public sealed class OrderRepository(IDataConnectionScope scope, IDataSqlServiceAccessor accessor)
				: DataRepository<Order>(scope, accessor), IOrderRepository;

			[ExcludeFromRegistration]
			public sealed class HiddenRepository(IDataConnectionScope scope, IDataSqlServiceAccessor accessor)
				: DataRepository<Order>(scope, accessor), IOrderRepository;
			""");

		Assert.Empty(errors);
		Assert.Contains("typeof(global::App.OrderRepository)", output);
		Assert.DoesNotContain("global::App.HiddenRepository", output);
	}

	[Fact]
	public void Repository_IsBuiltOnce_AndEachInterfaceForwardsToIt()
	{
		(string output, IReadOnlyList<Diagnostic> errors) = Run(Usings + """
			namespace App;

			public sealed class Order { public int Id { get; set; } }

			public interface IOrderRepository : IDataRepository<Order> { }

			public sealed class OrderRepository(IDataConnectionScope scope, IDataSqlServiceAccessor accessor)
				: DataRepository<Order>(scope, accessor), IOrderRepository;
			""");

		Assert.Empty(errors);
		Assert.Contains("new global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor(typeof(global::App.OrderRepository), typeof(global::App.OrderRepository), lifetime)", output);
		Assert.Contains("new global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor(typeof(global::App.IOrderRepository), static provider => global::Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<global::App.OrderRepository>(provider), lifetime)", output);
	}

	private static (string Output, IReadOnlyList<Diagnostic> Errors) Run(string source)
	{
		CSharpGeneratorDriver.Create(new DataRepositoryRegistrationGenerator())
			.RunGeneratorsAndUpdateCompilation(Compile(source), out Compilation updated, out _);

		string output = string.Concat(updated.SyntaxTrees.Skip(1).Select(tree => tree.ToString()));
		return (output, [.. updated.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)]);
	}

	private static CSharpCompilation Compile(string source)
	{
		string runtimeDirectory = System.IO.Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		MetadataReference[] references = [.. new[]
		{
			typeof(object).Assembly.Location,
			typeof(DataRecordMetadata).Assembly.Location,
			typeof(DbDataReader).Assembly.Location,
			typeof(IServiceCollection).Assembly.Location,
			typeof(System.Linq.Expressions.Expression).Assembly.Location,
			typeof(System.Collections.Generic.IAsyncEnumerable<>).Assembly.Location,
			System.IO.Path.Combine(runtimeDirectory, "System.Runtime.dll"),
			System.IO.Path.Combine(runtimeDirectory, "System.Collections.dll"),
			System.IO.Path.Combine(runtimeDirectory, "System.ComponentModel.dll"),
			System.IO.Path.Combine(runtimeDirectory, "System.Threading.Tasks.dll"),
			System.IO.Path.Combine(runtimeDirectory, "netstandard.dll"),
		}.Distinct(StringComparer.OrdinalIgnoreCase).Select(path => MetadataReference.CreateFromFile(path))];

		return CSharpCompilation.Create(
			"App",
			[CSharpSyntaxTree.ParseText(source)],
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
	}
}
