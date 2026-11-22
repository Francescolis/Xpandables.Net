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
using System.IO;
using System.Linq;
using System.Reflection;
using System.Sagas;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

public sealed class SagaRegistrationGeneratorTests
{
	private const string Shapes = """
		using System;
		using System.Events.IntegrationEvents;
		using System.Sagas;

		namespace Shop;

		public sealed record Placed(Guid OrderId) : IntegrationEvent;
		public sealed record Paid : IntegrationEvent;
		public sealed class OrderData { public Guid OrderId { get; set; } }

		[SagaName("Shop.Order")]
		public sealed class OrderSaga : Saga<OrderData>
		{
			protected override void Configure(ISagaBuilder<OrderData> saga) =>
				saga.StartWith<Placed>(e => e.OrderId.ToString("N")).Step("Pay").On<Paid>();
		}

		[SagaName("Shop.Refund")]
		internal sealed class RefundSaga : Saga<OrderData>
		{
			protected override void Configure(ISagaBuilder<OrderData> saga) =>
				saga.StartWith<Placed>(e => e.OrderId.ToString("N")).Step("Refund").On<Paid>();
		}

		public abstract class BaseSaga : Saga<OrderData>;
		""";

	[Fact]
	public void EverySaga_IsRegistered_AndTheOutputCompiles()
	{
		GeneratorRun run = Run(Shapes, "Shop.Orders");

		Assert.Empty(run.Errors);
		Assert.Empty(run.Warnings);
		Assert.Equal("ShopOrdersSagaRegistrations.g.cs", run.HintName);
		Assert.Contains("public static global::Microsoft.Extensions.DependencyInjection.IServiceCollection AddXShopOrdersSagas(", run.Output, StringComparison.Ordinal);
		Assert.Contains("ISagaExtensions.AddXSaga<global::Shop.OrderSaga>(services);", run.Output, StringComparison.Ordinal);
		Assert.Contains("ISagaExtensions.AddXSaga<global::Shop.RefundSaga>(services);", run.Output, StringComparison.Ordinal);
		Assert.DoesNotContain("BaseSaga", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void AnExcludedSaga_IsLeftOut()
	{
		GeneratorRun run = Run(Shapes + """

			[System.AttributeUsage(System.AttributeTargets.Class)]
			public sealed class ExcludeFromRegistrationAttribute : System.Attribute;

			[ExcludeFromRegistration]
			[SagaName("Shop.Order", Version = 2)]
			public sealed class OrderSagaV2 : Saga<OrderData>
			{
				protected override void Configure(ISagaBuilder<OrderData> saga) =>
					saga.StartWith<Placed>(e => e.OrderId.ToString("N")).Step("Pay").On<Paid>();
			}
			""", "Shop.Orders");

		Assert.Empty(run.Errors);
		Assert.DoesNotContain("OrderSagaV2", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void ASagaWithoutPublicParameterlessConstructor_ReportsXSG001()
	{
		GeneratorRun run = Run(Shapes + """

			[SagaName("Shop.Odd")]
			public sealed class OddSaga(int value) : Saga<OrderData>
			{
				public int Value => value;
				protected override void Configure(ISagaBuilder<OrderData> saga) =>
					saga.StartWith<Placed>(e => e.OrderId.ToString("N")).Step("Pay").On<Paid>();
			}
			""", "Shop.Orders");

		Diagnostic warning = Assert.Single(run.Warnings);
		Assert.Equal("XSG001", warning.Id);
		Assert.Contains("parameterless constructor", warning.GetMessage(Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
		Assert.DoesNotContain("OddSaga", run.Output, StringComparison.Ordinal);
	}

	[Fact]
	public void WithoutSagas_NothingIsGenerated()
	{
		GeneratorRun run = Run("namespace Shop; public sealed class Nothing;", "Shop.Orders");

		Assert.Empty(run.Result.GeneratedTrees);
	}

	private sealed record GeneratorRun(Compilation Compilation, GeneratorDriverRunResult Result)
	{
		public string Output => Result.GeneratedTrees.Single().GetText().ToString();

		public string HintName => Result.Results.Single().GeneratedSources.Single().HintName;

		public IReadOnlyList<Diagnostic> Diagnostics => [.. Result.Diagnostics, .. Compilation.GetDiagnostics()];

		public IReadOnlyList<Diagnostic> Errors => [.. Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)];

		public IReadOnlyList<Diagnostic> Warnings => [.. Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning)];
	}

	private static GeneratorRun Run(string source, string assemblyName)
	{
		CSharpCompilation compilation = CSharpCompilation.Create(
			assemblyName,
			[CSharpSyntaxTree.ParseText(source)],
			GetReferences(),
			new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
		GeneratorDriver driver = CSharpGeneratorDriver.Create(new SagaRegistrationGenerator())
			.RunGeneratorsAndUpdateCompilation(compilation, out Compilation output, out _);
		return new GeneratorRun(output, driver.GetRunResult());
	}

	private static MetadataReference[] GetReferences()
	{
		var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var references = new List<MetadataReference>();

		void Add(string? path)
		{
			if (!string.IsNullOrEmpty(path) && paths.Add(path))
			{
				references.Add(MetadataReference.CreateFromFile(path));
			}
		}

		Add(typeof(object).Assembly.Location);
		Add(typeof(IServiceCollection).Assembly.Location);
		Add(typeof(ServiceCollection).Assembly.Location);
		Add(typeof(Saga).Assembly.Location);
		Add(typeof(System.Events.IEvent).Assembly.Location);
		foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
		{
			if (!assembly.IsDynamic && !string.IsNullOrEmpty(assembly.Location))
			{
				Add(assembly.Location);
			}
		}

		foreach (string name in new[] { "netstandard", "System.Runtime" })
		{
			try
			{
				Add(Assembly.Load(name).Location);
			}
			catch (FileNotFoundException)
			{
			}
		}

		return [.. references];
	}
}
