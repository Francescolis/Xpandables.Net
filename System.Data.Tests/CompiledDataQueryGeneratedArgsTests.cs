namespace System.Data.Tests;

/// <summary>
/// Covers argument types whose <see cref="IDataQueryArgs"/> plumbing is emitted by the
/// <c>[DataQueryArgs]</c> source generator: the interface, <c>ReadSlots()</c>, and a placeholder
/// built through the real constructor.
/// </summary>
public sealed class CompiledDataQueryGeneratedArgsTests
{
	[Fact]
	public void Generated_Type_Should_Implement_Interface_And_ReadSlots()
	{
		var filter = new GeneratedFilter(MinPrice: 2m, CategoryId: 3, NamePart: "x", PageIndex: 4, PageSize: 5);

		IDataQueryArgs args = filter;

		Assert.Equal([2m, 3, "x", 4, 5], args.ReadSlots());
	}

	[Fact]
	public void Generated_Placeholder_Should_Carry_Markers_Through_The_Constructor()
	{
		GeneratedFilter placeholder = DataQueryArgs.CreatePlaceholder<GeneratedFilter>();

		Assert.Equal(DataQueryArgs.PagingMarker(1), placeholder.CategoryId);
		Assert.Equal(DataQueryArgs.PagingMarker(3), placeholder.PageIndex);
		Assert.Equal(DataQueryArgs.PagingMarker(4), placeholder.PageSize);
		Assert.Equal(0m, placeholder.MinPrice);
		Assert.Null(placeholder.NamePart);
	}

	[Fact]
	public void Compiled_Query_Should_Bind_A_Generated_Type()
	{
		var builder = new MsDataSqlBuilder();
		CompiledDataQuery<GeneratedProduct, GeneratedFilter, GeneratedProduct> compiled =
			DataQuery.Compile<GeneratedProduct, GeneratedFilter, GeneratedProduct>(args =>
				DataQuery.For<GeneratedProduct>()
					.Where(p => p.Price > args.MinPrice && p.CategoryId == args.CategoryId && p.Name.Contains(args.NamePart))
					.OrderBy(p => p.Id)
					.Page(args.PageIndex, args.PageSize)
					.Build());

		SqlQueryResult bound = compiled.Bind(new GeneratedFilter(9.5m, 4, "wid", 2, 25)).BuildSelect(builder);

		Assert.Equal([9.5m, 4, "%wid%", 50, 25], bound.Parameters.Select(p => p.Value).ToArray());
	}

	[Fact]
	public void Generated_Class_With_Settable_Int_Should_Get_Marker_Through_Initializer()
	{
		GeneratedMutableFilter placeholder = DataQueryArgs.CreatePlaceholder<GeneratedMutableFilter>();

		Assert.Equal(DataQueryArgs.PagingMarker(1), placeholder.Offset);
		Assert.Equal(DataQueryArgs.PagingMarker(2), placeholder.Limit);
		Assert.Equal([false, placeholder.Offset, placeholder.Limit], placeholder.ReadSlots());
	}

	[Fact]
	public void Generated_Nested_Type_Should_Work()
	{
		Outer.NestedFilter placeholder = DataQueryArgs.CreatePlaceholder<Outer.NestedFilter>();

		Assert.Equal(DataQueryArgs.PagingMarker(0), placeholder.Top);
	}

	[Fact]
	public void Generated_Type_Should_Describe_Itself_Through_The_Static_Contract()
	{
		GeneratedFilter placeholder = CreateThroughContract<GeneratedFilter>();

		Assert.Equal(["MinPrice", "CategoryId", "NamePart", "PageIndex", "PageSize"], SlotNamesThroughContract<GeneratedFilter>());
		Assert.Equal(DataQueryArgs.PagingMarker(1), placeholder.CategoryId);
		Assert.Equal(DataQueryArgs.PagingMarker(4), placeholder.PageSize);
		Assert.Equal(SlotNamesThroughContract<GeneratedFilter>(), DataQueryArgs.GetSlotNames(typeof(GeneratedFilter)));
	}

	[Fact]
	public void Hand_Written_Static_Contract_Should_Register_Without_A_Factory()
	{
		DataQueryArgs.Register<HandWrittenArgs>();

		Assert.True(DataQueryArgs.IsRegistered(typeof(HandWrittenArgs)));
		Assert.Equal(["Name", "Top"], DataQueryArgs.GetSlotNames(typeof(HandWrittenArgs)));
		Assert.Equal(DataQueryArgs.PagingMarker(1), DataQueryArgs.CreatePlaceholder<HandWrittenArgs>().Top);
	}

	private static TArgs CreateThroughContract<TArgs>()
		where TArgs : IDataQueryArgs<TArgs> => TArgs.CreatePlaceholder();

	private static IReadOnlyList<string> SlotNamesThroughContract<TArgs>()
		where TArgs : IDataQueryArgs<TArgs> => TArgs.SlotNames;
}

/// <summary>An argument type that implements the static contract itself, without the generator.</summary>
public sealed record HandWrittenArgs(string Name, int Top) : IDataQueryArgs<HandWrittenArgs>
{
	public static IReadOnlyList<string> SlotNames { get; } = ["Name", "Top"];

	public static HandWrittenArgs CreatePlaceholder() => new(default!, DataQueryArgs.PagingMarker(1));

	public object?[] ReadSlots() => [Name, Top];
}

[DataQueryArgs]
public sealed partial record GeneratedFilter(decimal MinPrice, int CategoryId, string NamePart, int PageIndex, int PageSize);

[DataQueryArgs]
public sealed partial class GeneratedMutableFilter
{
	public bool OnlyActive { get; set; }
	public int Offset { get; set; }
	public int Limit { get; init; }
}

public static partial class Outer
{
	[DataQueryArgs]
	public sealed partial record NestedFilter(int Top);
}

public sealed class GeneratedProduct
{
	public int Id { get; set; }
	public string Name { get; set; } = string.Empty;
	public decimal Price { get; set; }
	public int CategoryId { get; set; }
}
