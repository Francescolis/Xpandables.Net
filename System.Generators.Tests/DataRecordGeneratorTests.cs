namespace System.Generators.Tests;

using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

public sealed class DataRecordGeneratorTests
{
	private const string Usings = """
		using System;
		using System.ComponentModel.DataAnnotations;
		using System.ComponentModel.DataAnnotations.Schema;
		using System.Data;

		""";

	[Fact]
	public void Class_WithTableColumnKeyAndGenerated_EmitsMetadata()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataRecord]
			[Table("Orders", Schema = "sales")]
			public sealed class Order
			{
				[Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
				public int Id { get; set; }

				[Column("order_name", TypeName = "varchar(50)")]
				public string Name { get; set; } = "";

				public decimal? Total { get; set; }

				[NotMapped]
				public string Display => Name;
			}
			""");

		Assert.Empty(run.Errors);
		string output = run.Source("App.Order.DataRecord.g.cs");
		Assert.Contains("internal sealed class App_OrderDataRecordMetadata : global::System.Data.DataRecordMetadata<global::App.Order>", output);
		Assert.Contains("\"Orders\",", output);
		Assert.Contains("\"sales\",", output);
		Assert.Contains("new(\"Id\", \"Id\", typeof(int), null, false, true, global::System.Data.DataColumnGeneration.Identity, false, true),", output);
		Assert.Contains("new(\"Name\", \"order_name\", typeof(string), \"varchar(50)\", false, false, global::System.Data.DataColumnGeneration.None, false, true),", output);
		Assert.Contains("new(\"Total\", \"Total\", typeof(decimal?), null, true, false, global::System.Data.DataColumnGeneration.None, false, true),", output);
		Assert.DoesNotContain("\"Display\"", output);
		Assert.Contains("if (c[1] >= 0 && !reader.IsDBNull(c[1])) record.Name = global::System.Data.DataRecordValue.Read<string>(reader, c[1]);", output);
		Assert.Contains("global::System.Data.DataRecords.Register(new global::System.Data.Generated.App_OrderDataRecordMetadata());", run.Source("DataRecords.Registrations.g.cs"));
	}

	[Fact]
	public void PositionalRecord_EmitsConstructorReader()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataRecord]
			public sealed record Pair(int Id, string Text);
			""");

		Assert.Empty(run.Errors);
		string output = run.Source("App.Pair.DataRecord.g.cs");
		Assert.Contains("new(new string[] { \"Id\", \"Text\" }, new int[] { 0, 1 }),", output);
		Assert.Contains("record = new global::App.Pair(global::System.Data.DataRecordValue.ReadArgument<int>(reader, a[0], \"Id\"), global::System.Data.DataRecordValue.ReadArgument<string>(reader, a[1], \"Text\"));", output);
		Assert.Contains("false)", output);
	}

	[Fact]
	public void InitAndRequiredMembers_UseUnsafeAccessors()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataRecord]
			public sealed class Ticket
			{
				public required int Id { get; init; }

				public string Title { get; private set; } = "";
			}
			""");

		Assert.Empty(run.Errors);
		string output = run.Source("App.Ticket.DataRecord.g.cs");
		Assert.Contains("[global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Constructor)]", output);
		Assert.Contains("Name = \"set_Id\")]", output);
		Assert.Contains("Name = \"set_Title\")]", output);
	}

	[Fact]
	public void AssemblyForm_EmitsForAReferencedType()
	{
		GeneratorRun run = Run(Usings + """
			[assembly: DataRecord(typeof(Lib.Customer))]
			[assembly: DataRecord(typeof(Lib.Address))]

			namespace Lib
			{
				public sealed class Customer { public int Id { get; set; } }

				public sealed class Address { public int Id { get; set; } }
			}
			""");

		Assert.Empty(run.Errors);
		Assert.Contains("internal sealed class Lib_CustomerDataRecordMetadata", run.Source("Lib.Customer.DataRecord.g.cs"));
		string registrations = run.Source("DataRecords.Registrations.g.cs");
		Assert.Contains("Lib_CustomerDataRecordMetadata()", registrations);
		Assert.Contains("Lib_AddressDataRecordMetadata()", registrations);
	}

	[Fact]
	public void CompositeKey_MarksEveryKey()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataRecord]
			public sealed class Line
			{
				[Key] public int OrderId { get; set; }
				[Key] public int Number { get; set; }
				public int Id { get; set; }
			}
			""");

		string output = run.Source("App.Line.DataRecord.g.cs");
		Assert.Contains("new(\"OrderId\", \"OrderId\", typeof(int), null, false, true,", output);
		Assert.Contains("new(\"Number\", \"Number\", typeof(int), null, false, true,", output);
		Assert.Contains("new(\"Id\", \"Id\", typeof(int), null, false, false,", output);
	}

	[Fact]
	public void NoKeyAttribute_IdIsTheKey()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataRecord]
			public sealed class Tag { public int Id { get; set; } public string Name { get; set; } = ""; }
			""");

		Assert.Contains("new(\"Id\", \"Id\", typeof(int), null, false, true,", run.Source("App.Tag.DataRecord.g.cs"));
	}

	[Fact]
	public void NullableAnnotations_DriveIsNullable()
	{
		GeneratorRun run = Run(Usings + """
			namespace App
			{
				[DataRecord]
				public sealed class Person
				{
					public string Name { get; set; } = "";
					public string? Nickname { get; set; }
					[Required] public string? Code { get; set; }
					public int? Age { get; set; }
				}
			}

			#nullable disable
			namespace App
			{
				[DataRecord]
				public sealed class Legacy { public string Name { get; set; } }
			}
			""");

		Assert.Empty(run.Errors);
		string person = run.Source("App.Person.DataRecord.g.cs");
		Assert.Contains("new(\"Name\", \"Name\", typeof(string), null, false,", person);
		Assert.Contains("new(\"Nickname\", \"Nickname\", typeof(string), null, true,", person);
		Assert.Contains("new(\"Code\", \"Code\", typeof(string), null, false,", person);
		Assert.Contains("new(\"Age\", \"Age\", typeof(int?), null, true,", person);
		Assert.Contains("new(\"Name\", \"Name\", typeof(string), null, true,", run.Source("App.Legacy.DataRecord.g.cs"));
	}

	[Fact]
	public void Struct_IsReadThroughALocal()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataRecord]
			public struct Point { public int X { get; set; } public int Y { get; init; } }
			""");

		Assert.Empty(run.Errors);
		Assert.Contains("ref global::App.Point record", run.Source("App.Point.DataRecord.g.cs"));
	}

	[Fact]
	public void ConcurrencyCheck_IsIncremented()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataRecord]
			public sealed class Doc
			{
				public int Id { get; set; }
				[ConcurrencyCheck] public long Version { get; set; }
				[Timestamp] public byte[]? RowVersion { get; set; }
			}
			""");

		Assert.Empty(run.Errors);
		string output = run.Source("App.Doc.DataRecord.g.cs");
		Assert.Contains("record.Version = record.Version + 1;", output);
		Assert.Contains("new(\"Version\", \"Version\", typeof(long), null, false, false, global::System.Data.DataColumnGeneration.None, true, true),", output);
		Assert.Contains("new(\"RowVersion\", \"RowVersion\", typeof(byte[]), null, true, false, global::System.Data.DataColumnGeneration.RowVersion, true, true),", output);
	}

	[Theory]
	[InlineData("XDR001", "public sealed class Bad { private Bad() { } public int Id { get; set; } }")]
	[InlineData("XDR002", "public sealed class Bad { public int Id { get; set; } public System.Collections.Generic.List<int> Items { get; set; } = new(); }")]
	[InlineData("XDR003", "public sealed class Bad<T> { public int Id { get; set; } }")]
	[InlineData("XDR003", "public abstract class Bad { public int Id { get; set; } }")]
	[InlineData("XDR004", "public sealed class Bad { public int Id { get; set; } [ConcurrencyCheck] public string Version { get; set; } = \"\"; }")]
	[InlineData("XDR004", "public sealed class Bad { public int Id { get; set; } [ConcurrencyCheck] public int Version { get; init; } }")]
	[InlineData("XDR004", "public struct Bad { public int Id { get; set; } [ConcurrencyCheck] public int Version { get; set; } }")]
	public void InvalidRecord_ReportsItsDiagnostic_AndEmitsNothing(string id, string declaration)
	{
		GeneratorRun run = Run(Usings + "namespace App;\n\n[DataRecord]\n" + declaration);

		Assert.Contains(run.Diagnostics, diagnostic => diagnostic.Id == id && diagnostic.Severity == DiagnosticSeverity.Error);
		Assert.DoesNotContain(run.HintNames, hint => hint.StartsWith("App.Bad", StringComparison.Ordinal));
	}

	[Fact]
	public void PrivateNestedType_ReportsXDR003()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public static class Outer
			{
				[DataRecord]
				private sealed class Hidden { public int Id { get; set; } }
			}
			""");

		Assert.Contains(run.Diagnostics, diagnostic => diagnostic.Id == "XDR003");
	}

	[Fact]
	public void NoAttribute_EmitsNothing()
	{
		GeneratorRun run = Run(Usings + "namespace App; public sealed class Plain { public int Id { get; set; } }");

		Assert.Empty(run.HintNames);
		Assert.Empty(run.Diagnostics);
	}

	[Fact]
	public void UnchangedInput_IsCached()
	{
		CSharpCompilation compilation = Compile(Usings + """
			namespace App;

			[DataRecord]
			public sealed class Order { public int Id { get; set; } }
			""");
		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			[new DataRecordGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
		driver = driver.RunGenerators(compilation);

		CSharpCompilation edited = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("namespace Other; public sealed class Unrelated { }"));
		GeneratorRunResult result = driver.RunGenerators(edited).GetRunResult().Results[0];

		IncrementalGeneratorRunStep[] steps = [.. result.TrackedSteps["DataRecordTypes"], .. result.TrackedOutputSteps.SelectMany(step => step.Value)];
		Assert.NotEmpty(steps);
		Assert.All(
			steps.SelectMany(step => step.Outputs),
			output => Assert.True(
				output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged,
				$"step output was {output.Reason}"));
	}

	private sealed record GeneratorRun(
		ImmutableArray<GeneratedSourceResult> Sources,
		ImmutableArray<Diagnostic> Diagnostics,
		ImmutableArray<Diagnostic> Errors)
	{
		public IEnumerable<string> HintNames => Sources.Select(source => source.HintName);

		public string Source(string hintName) => Sources.Single(source => source.HintName == hintName).SourceText.ToString();
	}

	/// <summary>Runs the generator and compiles its output: <see cref="GeneratorRun.Errors"/> are the compilation errors.</summary>
	private static GeneratorRun Run(string source)
	{
		CSharpCompilation compilation = Compile(source);
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new DataRecordGenerator())
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
		GeneratorRunResult result = driver.GetRunResult().Results[0];

		return new GeneratorRun(
			result.GeneratedSources,
			result.Diagnostics,
			[.. output.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)]);
	}

	private static CSharpCompilation Compile(string source) =>
		CSharpCompilation.Create(
			"App",
			[CSharpSyntaxTree.ParseText(source)],
			References(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

	private static MetadataReference[] References()
	{
		string runtimeDirectory = System.IO.Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		IEnumerable<string> paths = new[]
		{
			typeof(object).Assembly.Location,
			typeof(DataRecordMetadata).Assembly.Location,
			typeof(DbDataReader).Assembly.Location,
			typeof(KeyAttribute).Assembly.Location,
			typeof(System.ComponentModel.DataAnnotations.Schema.TableAttribute).Assembly.Location,
			System.IO.Path.Combine(runtimeDirectory, "System.Runtime.dll"),
			System.IO.Path.Combine(runtimeDirectory, "System.Collections.dll"),
			System.IO.Path.Combine(runtimeDirectory, "netstandard.dll"),
		}.Distinct(StringComparer.OrdinalIgnoreCase);

		return [.. paths.Select(path => MetadataReference.CreateFromFile(path))];
	}
}
