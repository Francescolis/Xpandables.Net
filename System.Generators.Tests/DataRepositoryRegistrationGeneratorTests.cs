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
		Assert.Contains("new global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor(typeof(global::App.IOrderRepository), typeof(global::App.OrderRepository), lifetime)", output);
		Assert.Contains("new global::Microsoft.Extensions.DependencyInjection.ServiceDescriptor(typeof(global::System.Data.IDataRepository<global::App.Order>), typeof(global::App.OrderRepository), lifetime)", output);
		Assert.DoesNotContain("typeof(global::System.Data.IDataRepository),", output);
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

	private static (string Output, IReadOnlyList<Diagnostic> Errors) Run(string source)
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

		var compilation = CSharpCompilation.Create(
			"App",
			[CSharpSyntaxTree.ParseText(source)],
			references,
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
		CSharpGeneratorDriver.Create(new DataRepositoryRegistrationGenerator())
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updated, out _);

		string output = string.Concat(updated.SyntaxTrees.Skip(1).Select(tree => tree.ToString()));
		return (output, [.. updated.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)]);
	}
}
