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
	public void ValueObjectColumn_ReadsAndWritesThePrimitive()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataValue]
			public readonly record struct OrderId(Guid Value);

			[DataRecord]
			public sealed class Order
			{
				[Key]
				public OrderId Id { get; set; }

				public string Name { get; set; } = "";
			}
			""", withValues: true);

		Assert.Empty(run.Errors);
		Assert.Empty(run.Diagnostics);
		string output = run.Source("App.Order.DataRecord.g.cs");
		Assert.Contains("new(\"Id\", \"Id\", typeof(global::System.Guid), null, false, true, global::System.Data.DataColumnGeneration.None, false, true, typeof(global::App.OrderId)),", output);
		Assert.Contains("new(\"Name\", \"Name\", typeof(string), null, false, false, global::System.Data.DataColumnGeneration.None, false, true),", output);
		Assert.Contains("if (c[0] >= 0 && !reader.IsDBNull(c[0])) record.Id = new global::App.OrderId(global::System.Data.DataRecordValue.Read<global::System.Guid>(reader, c[0]));", output);
		Assert.Contains("0 => (object?)record.Id.Value,", output);
	}

	[Fact]
	public void NullableValueObjectColumn()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataValue]
			public readonly record struct OrderId(Guid Value);

			[DataRecord]
			public sealed class Order
			{
				public int Id { get; set; }

				public OrderId? Parent { get; set; }
			}
			""", withValues: true);

		Assert.Empty(run.Errors);
		string output = run.Source("App.Order.DataRecord.g.cs");
		Assert.Contains("new(\"Parent\", \"Parent\", typeof(global::System.Guid?), null, true, false, global::System.Data.DataColumnGeneration.None, false, true, typeof(global::App.OrderId)),", output);
		Assert.Contains("record.Parent = new global::App.OrderId(global::System.Data.DataRecordValue.Read<global::System.Guid>(reader, c[1]));", output);
		Assert.Contains("1 => record.Parent is { } v1 ? (object?)v1.Value : null,", output);
	}

	[Fact]
	public void ClassValueObjectColumn()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataValue]
			public sealed class Email
			{
				private Email(string address) => Address = address;

				public string Address { get; }

				public static Email From(string address) => new(address);
			}

			[DataRecord]
			public sealed record Contact(int Id, Email? Mail);
			""", withValues: true);

		Assert.Empty(run.Errors);
		string output = run.Source("App.Contact.DataRecord.g.cs");
		Assert.Contains("new(\"Mail\", \"Mail\", typeof(string), null, true, false, global::System.Data.DataColumnGeneration.None, false, true, typeof(global::App.Email)),", output);
		Assert.Contains("reader.IsDBNull(a[1]) ? default(global::App.Email)! : global::App.Email.From(global::System.Data.DataRecordValue.Read<string>(reader, a[1]))", output);
		Assert.Contains("1 => (object?)record.Mail?.Address,", output);
	}

	[Fact]
	public void PositionalValueObjectArguments()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataValue]
			public readonly record struct OrderId(Guid Value);

			[DataRecord]
			public sealed record Line(OrderId Id, OrderId? Parent);
			""", withValues: true);

		Assert.Empty(run.Errors);
		string output = run.Source("App.Line.DataRecord.g.cs");
		Assert.Contains("new global::App.OrderId(global::System.Data.DataRecordValue.ReadArgument<global::System.Guid>(reader, a[0], \"Id\"))", output);
		Assert.Contains("reader.IsDBNull(a[1]) ? default(global::App.OrderId?) : new global::App.OrderId(global::System.Data.DataRecordValue.Read<global::System.Guid>(reader, a[1]))", output);
	}

	[Fact]
	public void AssemblyDeclaredValueObjectColumn()
	{
		GeneratorRun run = Run(Usings + """
			[assembly: DataValue(typeof(App.Code))]

			namespace App;

			public readonly record struct Code(int Value);

			[DataRecord]
			public sealed class Item
			{
				public Code Id { get; set; }
			}
			""", withValues: true);

		Assert.Empty(run.Errors);
		Assert.Contains("typeof(int), null, false, true, global::System.Data.DataColumnGeneration.None, false, true, typeof(global::App.Code)),", run.Source("App.Item.DataRecord.g.cs"));
	}

	[Fact]
	public void ValueObjectFromReferencedAssembly()
	{
		CSharpCompilation library = CSharpCompilation.Create(
			"Lib",
			[CSharpSyntaxTree.ParseText(Usings + """
				[assembly: DataValue(typeof(Lib.Plain))]

				namespace Lib;

				[DataValue]
				public readonly record struct LibId(long Value);

				public readonly record struct Plain(short Value);
				""")],
			References(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
		CSharpCompilation app = Compile(Usings + """
			namespace App;

			[DataRecord]
			public sealed class Item
			{
				public Lib.LibId Id { get; set; }

				public Lib.Plain Rank { get; set; }
			}
			""").AddReferences(Image(library));

		GeneratorDriver driver = CSharpGeneratorDriver.Create(new DataRecordGenerator())
			.RunGeneratorsAndUpdateCompilation(app, out Compilation output, out _);
		string source = driver.GetRunResult().Results[0].GeneratedSources.Single(s => s.HintName == "App.Item.DataRecord.g.cs").SourceText.ToString();

		Assert.Empty(output.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
		Assert.Contains("typeof(long), null, false, true, global::System.Data.DataColumnGeneration.None, false, true, typeof(global::Lib.LibId)),", source);
		Assert.Contains("typeof(short), null, false, false, global::System.Data.DataColumnGeneration.None, false, true, typeof(global::Lib.Plain)),", source);
	}

	[Fact]
	public void ValueDeclaredByAReferencedAssembly_IsRegisteredByTheConsumer()
	{
		CSharpCompilation library = CSharpCompilation.Create(
			"Lib",
			[CSharpSyntaxTree.ParseText(Usings + """
				[assembly: DataValue(typeof(Lib.Plain))]

				namespace Lib;

				[DataValue]
				public readonly record struct LibId(long Value);

				public readonly record struct Plain(short Value);
				""")],
			References(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
		CSharpCompilation app = Compile(Usings + """
			namespace App;

			[DataRecord]
			public sealed class Item
			{
				public Lib.LibId Id { get; set; }

				public Lib.Plain Rank { get; set; }

				public Lib.Plain? Other { get; set; }
			}
			""").AddReferences(Image(library));

		GeneratorDriver driver = CSharpGeneratorDriver.Create(new DataRecordGenerator())
			.RunGeneratorsAndUpdateCompilation(app, out Compilation output, out _);
		string registrations = driver.GetRunResult().Results[0].GeneratedSources
			.Single(s => s.HintName == "DataRecords.Registrations.g.cs").SourceText.ToString();

		Assert.Empty(output.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
		Assert.Single(registrations.Split("DataValues.Register<global::Lib.Plain, short>(").Skip(1));
		Assert.DoesNotContain("Register<global::Lib.LibId", registrations, StringComparison.Ordinal);
	}

	[Fact]
	public void TwoPropertiesOneColumn_Xdr006_IsReportedAtTheSecondProperty()
	{
		string source = Usings + """
			namespace App;

			[DataRecord]
			public sealed class Twice
			{
				public int Id { get; set; }

				[Column("code")]
				public string A { get; set; } = "";

				[Column("Code")]
				public string B { get; set; } = "";
			}
			""";
		GeneratorRun run = Run(source);

		Diagnostic error = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XDR006");
		int line = Array.FindIndex(source.Split('\n'), text => text.Contains("public string B", StringComparison.Ordinal));
		Assert.Equal(line, error.Location.GetLineSpan().StartLinePosition.Line);
	}

	[Fact]
	public void SetValue_EmitsGeneratedColumnsOnly()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataRecord]
			public sealed class Stamped
			{
				[Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
				public long Id { get; set; }

				public string Name { get; set; } = "";

				[DatabaseGenerated(DatabaseGeneratedOption.Computed)]
				public string Upper { get; set; } = "";

				[Timestamp]
				public byte[]? Stamp { get; set; }
			}
			""");

		Assert.Empty(run.Errors);
		string output = run.Source("App.Stamped.DataRecord.g.cs");
		Assert.Contains("public override void SetValue(global::App.Stamped record, int column, object? value)", output);
		Assert.Contains("record.Id = global::System.Data.DataRecordValue.Convert<long>(value);", output);
		Assert.Contains("record.Upper = global::System.Data.DataRecordValue.Convert<string>(value);", output);
		Assert.Contains("record.Stamp = global::System.Data.DataRecordValue.Convert<byte[]>(value);", output);
		Assert.DoesNotContain("record.Name = global::System.Data.DataRecordValue.Convert", output);
	}

	[Fact]
	public void GetOnlyGeneratedColumn_WarnsXdr005_AndIsSkipped()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataRecord]
			public sealed class Computed
			{
				public int Id { get; set; }

				[DatabaseGenerated(DatabaseGeneratedOption.Computed)]
				public string Upper { get; } = "";
			}
			""");

		Assert.Empty(run.Errors);
		Diagnostic warning = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XDR005");
		Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
		Assert.Contains("'App.Computed.Upper' is generated by the database but has no setter", warning.GetMessage(), StringComparison.Ordinal);
		Assert.DoesNotContain("Upper = global::System.Data.DataRecordValue.Convert", run.Source("App.Computed.DataRecord.g.cs"));
	}

	[Fact]
	public void InitOnlyGeneratedColumn_UsesTheAccessor()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataRecord]
			public sealed class Keyed
			{
				[Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
				public int Id { get; init; }

				public string Name { get; set; } = "";
			}
			""");

		Assert.Empty(run.Errors);
		Assert.Contains("__Set_Id(record, global::System.Data.DataRecordValue.Convert<int>(value));", run.Source("App.Keyed.DataRecord.g.cs"));
	}

	[Fact]
	public void GeneratedValueObjectColumn_WrapsTheConvertedPrimitive()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataValue]
			public readonly record struct OrderId(Guid Value);

			[DataRecord]
			public sealed class Order
			{
				public int Id { get; set; }

				[DatabaseGenerated(DatabaseGeneratedOption.Computed)]
				public OrderId Token { get; set; }

				[DatabaseGenerated(DatabaseGeneratedOption.Computed)]
				public OrderId? Parent { get; set; }
			}
			""", withValues: true);

		Assert.Empty(run.Errors);
		string output = run.Source("App.Order.DataRecord.g.cs");
		Assert.Contains("record.Token = new global::App.OrderId(global::System.Data.DataRecordValue.Convert<global::System.Guid>(value));", output);
		Assert.Contains("record.Parent = value is null || value is global::System.DBNull ? default(global::App.OrderId?) : new global::App.OrderId(global::System.Data.DataRecordValue.Convert<global::System.Guid>(value));", output);
	}

	[Fact]
	public void TwoPropertiesOneColumn_Xdr006()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataRecord]
			public sealed class Twice
			{
				public int Id { get; set; }

				[Column("code")]
				public string A { get; set; } = "";

				[Column("Code")]
				public string B { get; set; } = "";
			}
			""");

		Diagnostic error = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XDR006");
		Assert.Equal(DiagnosticSeverity.Error, error.Severity);
		Assert.Contains("'App.Twice.A' and 'App.Twice.B' both map to column 'Code'", error.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public void VerbatimPropertyName_Compiles()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataRecord]
			public sealed class Keyworded
			{
				public int Id { get; set; }

				public string @class { get; set; } = "";

				[ConcurrencyCheck]
				public int @event { get; set; }
			}
			""");

		Assert.Empty(run.Errors);
		Assert.Contains("record.@class = ", run.Source("App.Keyworded.DataRecord.g.cs"));
	}

	[Fact]
	public void ObsoleteProperty_NoWarningInGeneratedCode()
	{
		CSharpCompilation compilation = Compile(Usings + """
			namespace App;

			[DataRecord]
			public sealed class Aging
			{
				public int Id { get; set; }

				[Obsolete]
				public string Old { get; set; } = "";

				[Obsolete("Use Id.")]
				public string Older { get; set; } = "";
			}
			""");
		_ = CSharpGeneratorDriver.Create(new DataRecordGenerator()).RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);

		Assert.DoesNotContain(
			output.GetDiagnostics(),
			diagnostic => diagnostic.Id is "CS0612" or "CS0618" && diagnostic.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true);
	}

	[Fact]
	public void RefStructConstructor_IsSkipped()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataRecord]
			public sealed class Spanned
			{
				public Spanned()
				{
				}

				public Spanned(Span<int> values) => Id = values.Length;

				public unsafe Spanned(int* value) => Id = *value;

				public int Id { get; set; }
			}
			""");

		Assert.Empty(run.Errors);
		string output = run.Source("App.Spanned.DataRecord.g.cs");
		Assert.DoesNotContain("ReadArgument<global::System.Span<int>>", output);
		Assert.DoesNotContain("int*", output);
	}

	[Fact]
	public void StructWithUnsatisfiedRequired_Xdr003()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataRecord]
			public struct Point
			{
				public required int Id { get; set; }
			}
			""");

		Diagnostic error = Assert.Single(run.Diagnostics, diagnostic => diagnostic.Id == "XDR003");
		Assert.Contains("a struct with required members needs a constructor marked [SetsRequiredMembers]", error.GetMessage(), StringComparison.Ordinal);
	}

	[Fact]
	public void NotMappedNewProperty_HidesTheBase()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			public class Coded
			{
				public string Code { get; set; } = "";
			}

			[DataRecord]
			public sealed class Derived : Coded
			{
				public int Id { get; set; }

				[NotMapped]
				public new string Code { get; set; } = "";
			}
			""");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain("\"Code\"", run.Source("App.Derived.DataRecord.g.cs"));
	}

	[Fact]
	public void SafeNames_DoNotCollide()
	{
		GeneratorRun run = Run(Usings + """
			namespace A
			{
				[DataRecord]
				public sealed class B_C { public int Id { get; set; } }
			}

			namespace A_B
			{
				[DataRecord]
				public sealed class C { public int Id { get; set; } }
			}
			""");

		Assert.Empty(run.Errors);
	}

	[Fact]
	public void GeneratedCode_HasNoWarnings()
	{
		CSharpCompilation compilation = Compile(Usings + """
			namespace App;

			[DataRecord]
			public sealed class Plain
			{
				public int Id { get; set; }

				public string Name { get; set; } = "";
			}

			[DataRecord]
			public struct Point
			{
				public int X { get; set; }

				[DatabaseGenerated(DatabaseGeneratedOption.Computed)]
				public int Y { get; set; }
			}
			""");
		_ = CSharpGeneratorDriver.Create(new DataRecordGenerator()).RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);

		Assert.Empty(output.GetDiagnostics().Where(diagnostic =>
			diagnostic.Severity >= DiagnosticSeverity.Warning
			&& diagnostic.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal) == true));
	}

	private const string UnicodeAttributeSource = """
		namespace Microsoft.EntityFrameworkCore
		{
			[System.AttributeUsage(System.AttributeTargets.Property)]
			public sealed class UnicodeAttribute(bool unicode = true) : System.Attribute { }
		}

		""";

	[Fact]
	public void UnicodeFalse_EmitsIsUnicodeFalse_AndBareOrTrueDoesNot()
	{
		GeneratorRun run = Run(Usings + UnicodeAttributeSource + """
			namespace App {

			[DataRecord]
			public sealed class Item
			{
				public int Id { get; set; }

				[Microsoft.EntityFrameworkCore.Unicode(false)]
				public string Plain { get; set; } = "";

				[Microsoft.EntityFrameworkCore.Unicode]
				public string Bare { get; set; } = "";

				[Microsoft.EntityFrameworkCore.Unicode(true)]
				public string Wide { get; set; } = "";
			}
			}
			""");

		Assert.Empty(run.Errors);
		string[] lines = run.Source("App.Item.DataRecord.g.cs").Split('\n');
		Assert.Contains("IsUnicode: false),", Assert.Single(lines, line => line.Contains("new(\"Plain\"", StringComparison.Ordinal)));
		Assert.DoesNotContain("IsUnicode", Assert.Single(lines, line => line.Contains("new(\"Bare\"", StringComparison.Ordinal)));
		Assert.DoesNotContain("IsUnicode", Assert.Single(lines, line => line.Contains("new(\"Wide\"", StringComparison.Ordinal)));
	}

	[Fact]
	public void ChangingOnlyTheUnicodeAttribute_ChangesTheModel()
	{
		static CSharpCompilation Source(string attribute) => Compile(Usings + UnicodeAttributeSource + $$"""
			namespace App {

			[DataRecord]
			public sealed class Item
			{
				public int Id { get; set; }

				{{attribute}}
				public string Plain { get; set; } = "";
			}
			}
			""");
		CSharpCompilation before = Source("[Microsoft.EntityFrameworkCore.Unicode(true)]");
		GeneratorDriver driver = CSharpGeneratorDriver.Create(
			[new DataRecordGenerator().AsSourceGenerator()],
			driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
		driver = driver.RunGenerators(before);

		CSharpCompilation after = before.ReplaceSyntaxTree(before.SyntaxTrees.Last(), Source("[Microsoft.EntityFrameworkCore.Unicode(false)]").SyntaxTrees.Last());
		GeneratorRunResult result = driver.RunGenerators(after).GetRunResult().Results[0];

		Assert.Contains(
			result.TrackedSteps["DataRecordTypes"].SelectMany(step => step.Outputs),
			output => output.Reason is IncrementalStepRunReason.Modified or IncrementalStepRunReason.New);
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

	[Fact] // an [Experimental] record and column type: the metadata file disables their ids
	public void ExperimentalRecordAndColumn_CompileWithoutErrors()
	{
		GeneratorRun run = Run("#pragma warning disable XPX001, XPX002\n" + Usings + """
			namespace App;

			[System.Diagnostics.CodeAnalysis.Experimental("XPX002")]
			public enum Stage { Draft, Final }

			[System.Diagnostics.CodeAnalysis.Experimental("XPX001")]
			[DataRecord]
			public sealed class Trial
			{
				public int Id { get; set; }
				public Stage Stage { get; set; }
			}
			""");

		Assert.Empty(run.Errors);
		Assert.Contains("#pragma warning disable CS0612, CS0618, XPX001, XPX002", run.Source("App.Trial.DataRecord.g.cs"), StringComparison.Ordinal);
	}

	[Fact] // an error-form [Obsolete] record cannot be referenced: reported, not generated
	public void ErrorObsoleteRecord_IsReported()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[System.Obsolete("gone", true)]
			[DataRecord]
			public sealed class Gone
			{
				public int Id { get; set; }
			}
			""");

		Assert.Contains(run.Diagnostics, diagnostic => diagnostic.Id == "XDR003" && diagnostic.GetMessage().Contains("[Obsolete] as an error", StringComparison.Ordinal));
		Assert.DoesNotContain("App.Gone.DataRecord.g.cs", run.HintNames);
	}

	[Fact] // a column whose type or property is [Obsolete] as an error: XDR003, with the way out
	public void ErrorObsoleteColumn_IsReported()
	{
		GeneratorRun run = Run("#pragma warning disable CS0612, CS0618\n" + Usings + """
			namespace App;

			[System.Obsolete("old")]
			public enum Legacy { A }

			[DataRecord]
			public sealed class Order
			{
				public int Id { get; set; }

				[System.Obsolete("gone", true)]
				public string? Note { get; set; }
			}
			""");

		Assert.Contains(run.Diagnostics, diagnostic => diagnostic.Id == "XDR003"
			&& diagnostic.GetMessage().Contains("'Note'", StringComparison.Ordinal)
			&& diagnostic.GetMessage().Contains("[NotMapped]", StringComparison.Ordinal));
		Assert.DoesNotContain("App.Order.DataRecord.g.cs", run.HintNames);
	}

	[Fact] // an error-form [Obsolete] constructor is not used; a warning-form one's id is disabled
	public void ObsoleteConstructors_AreSkippedOrSuppressed()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataRecord]
			public sealed class Order
			{
				[System.Obsolete("use the other", true)]
				public Order() { }

				[System.Obsolete("soon", DiagnosticId = "XPX009")]
				public Order(int id) => Id = id;

				public int Id { get; set; }
			}
			""");

		Assert.Empty(run.Errors);
		string output = run.Source("App.Order.DataRecord.g.cs");
		Assert.DoesNotContain("new global::App.Order()", output, StringComparison.Ordinal);
		Assert.Contains("XPX009", output, StringComparison.Ordinal);
	}

	[Fact] // the primitive behind a value column is named by the generated code: its id is disabled there too
	public void ExperimentalPrimitiveOfAValueColumn_IsSuppressed()
	{
		GeneratorRun run = Run("#pragma warning disable XPX003\n" + Usings + """
			namespace App;

			[System.Diagnostics.CodeAnalysis.Experimental("XPX003")]
			public enum Grade { Low, High }

			[DataValue]
			public readonly record struct Score(Grade Value);

			[DataRecord]
			public sealed class Exam
			{
				public int Id { get; set; }
				public Score Score { get; set; }
			}
			""", withValues: true);

		Assert.Empty(run.Errors);
		Assert.Contains("XPX003", run.Source("App.Exam.DataRecord.g.cs"), StringComparison.Ordinal);
	}

	[Fact] // a keyword type or property name: the file is named without '@', the code escapes it
	public void KeywordNames_AreEscaped()
	{
		GeneratorRun run = Run(Usings + """
			namespace App;

			[DataRecord]
			public sealed class @event
			{
				public int Id { get; set; }
				public string? @class { get; set; }
			}
			""");

		Assert.Empty(run.Errors);
		Assert.Contains("App.event.DataRecord.g.cs", run.HintNames);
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
	private static GeneratorRun Run(string source, bool withValues = false)
	{
		CSharpCompilation compilation = Compile(source);
		GeneratorDriver driver = (withValues
				? CSharpGeneratorDriver.Create(new DataRecordGenerator(), new DataValueGenerator())
				: CSharpGeneratorDriver.Create(new DataRecordGenerator()))
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
		GeneratorRunResult result = driver.GetRunResult().Results[0];

		return new GeneratorRun(
			result.GeneratedSources,
			result.Diagnostics,
			[.. output.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)]);
	}

	/// <summary>Compiles <paramref name="library"/> to an image, as a referenced package would be.</summary>
	private static MetadataReference Image(CSharpCompilation library)
	{
		using var stream = new System.IO.MemoryStream();
		Assert.True(library.Emit(stream).Success);
		return MetadataReference.CreateFromImage(stream.ToArray());
	}

	private static CSharpCompilation Compile(string source) =>
		CSharpCompilation.Create(
			"App",
			[CSharpSyntaxTree.ParseText(source)],
			References(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, allowUnsafe: true));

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
