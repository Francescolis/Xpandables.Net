namespace System.Data.Benchmarks;

[DataRecord]
public sealed class Product
{
	public int Id { get; set; }
	public string Name { get; set; } = string.Empty;
	public decimal Price { get; set; }
	public bool IsActive { get; set; }
	public int CategoryId { get; set; }
	public DateTime CreatedAt { get; set; }
}

public sealed record ProductDto(int Id, string Name, decimal Price);

[DataQueryArgs]
public sealed partial record ProductFilter(decimal MinPrice, int CategoryId, int PageIndex, int PageSize)
{
	public object?[] ReadSlots() => [MinPrice, CategoryId, PageIndex, PageSize];
}

[DataQueryArgs]
public sealed partial record ProductFilterGenerated(decimal MinPrice, int CategoryId, int PageIndex, int PageSize);
