using System.Rests;

using Microsoft.CodeAnalysis;

namespace System.Generators.Tests;

/// <summary>The generator findings of the System.Rests R1 whole-branch review, each pinned by the source that exposed it.</summary>
public sealed partial class RestRequestGeneratorTests
{
	[Fact] // Minor 1: an override of a virtual Build is written by hand
	public void OverrideOfAVirtualBuild_KeepsPriority()
	{
		GeneratorRun run = Run("""
			using System;
			using System.Rests;
			namespace App;
			public abstract class Base : IRestRequest, IRestAttributeBuilder
			{
				public virtual RestAttribute Build(IServiceProvider serviceProvider) => new RestGetAttribute("/base");
			}
			[RestGet("/ignored")]
			public sealed partial class Derived : Base
			{
				public override RestAttribute Build(IServiceProvider serviceProvider) => new RestGetAttribute("/override");
			}
			""", "App");

		Assert.Equal("/override", Build(run, "App.Derived").Path);
		Assert.Empty(run.Sources);
	}

	[Fact] // Minor 4: an element type generated code cannot name is a diagnostic, not a compiler error
	public void UnreachableStreamElement_Xrr003()
	{
		GeneratorRun library = Compile("""
			using System.Rests;
			namespace Lib;
			internal sealed record InternalRow(int Id);
			public abstract class LibBase : IRestRequestStream<InternalRow>, IRestAttributeBuilder
			{
				public RestAttribute Build(System.IServiceProvider serviceProvider) => new RestGetAttribute("/rows");
			}
			""", "Lib");

		GeneratorRun run = Run("""
			namespace App;
			public sealed partial class FromLib : Lib.LibBase;
			""", "App", library.Reference);

		Assert.Equal("XRR003", Assert.Single(run.Errors).Id);
		Assert.Empty(run.Sources);
	}

	[Fact] // Minor 6: hint names are compared ignoring case
	public void RequestsDifferingByCase_AreBothCompleted()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App;
			[RestGet("/upper")]
			public sealed partial class Item : IRestRequest;
			[RestGet("/lower")]
			public sealed partial class item : IRestRequest;
			""", "App");

		Assert.DoesNotContain(run.Diagnostics, diagnostic => diagnostic.Id == "CS8785");
		Assert.Equal("/upper", Build(run, "App.Item").Path);
		Assert.Equal("/lower", Build(run, "App.item").Path);
	}

	[Fact] // Minor 7: an obsolete attribute member warns where it is applied, not in generated code
	public void ObsoleteAttributeMembers_DoNotWarnInGeneratedCode()
	{
		GeneratorRun run = Run("""
			using System;
			using System.Rests;
			namespace App;
			public sealed class OldAttribute : RestAttribute
			{
				[Obsolete("old")]
				public OldAttribute(string path) => Path = path;
			}
			#pragma warning disable CS0618
			[Old("/old")]
			public sealed partial class Legacy : IRestRequest;
			#pragma warning restore CS0618
			""", "App");

		Assert.DoesNotContain(run.Warnings, diagnostic => diagnostic.Id is "CS0612" or "CS0618");
		Assert.Equal("/old", Build(run, "App.Legacy").Path);
	}

	[Fact] // declined-to-judge, ruled a finding: a namespace segment that is a keyword
	public void RequestInAKeywordNamespace_IsCompleted()
	{
		GeneratorRun run = Run("""
			using System.Rests;
			namespace App.@class;
			[RestGet("/k")]
			public sealed partial class Keyed : IRestRequest;
			""", "App");

		Assert.Equal("/k", Build(run, "App.class.Keyed").Path);
	}
}
