using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace System.Data.Tests;

public enum GoldenStatus { Draft = 0, Active = 1, Closed = 2 }

[Flags]
public enum GoldenFlags { None = 0, A = 1, B = 2, C = 4 }

[DataRecord]
[Table("Orders")]
public sealed class GoldenOrder
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.Identity)]
	public int Id { get; set; }

	public string Name { get; set; } = "";

	public string? Note { get; set; }

	public int Quantity { get; set; }

	public decimal Price { get; set; }

	public double Ratio { get; set; }

	public bool Active { get; set; }

	public bool? Archived { get; set; }

	public DateTime Created { get; set; }

	public DateTime? Shipped { get; set; }

	public GoldenStatus Status { get; set; }

	[Column(TypeName = "varchar(20)")]
	public GoldenStatus Stage { get; set; }

	public GoldenStatus? Review { get; set; }

	[Column(TypeName = "varchar(20)")]
	public GoldenStatus? Phase { get; set; }

	public GoldenFlags Flags { get; set; }

	public int CustomerId { get; set; }

	public int? ParentId { get; set; }

	public int? Rank { get; set; }

	[ConcurrencyCheck]
	public int Version { get; set; }
}

[DataRecord]
[Table("Customers", Schema = "sales")]
public sealed class GoldenCustomer
{
	[Key]
	public int Id { get; set; }

	public string Name { get; set; } = "";

	public string? City { get; set; }
}

[DataRecord]
[Table("Lines")]
public sealed class GoldenLine
{
	[Key]
	public int Id { get; set; }

	public int OrderId { get; set; }

	public decimal Amount { get; set; }
}

/// <summary>A data value: stored as its <see cref="int"/>.</summary>
[DataValue]
public readonly record struct OrderKey(int Value);

[DataRecord]
[Table("ValueOrders")]
public sealed class ValueOrder
{
	[Key]
	public OrderKey Id { get; set; }

	public OrderKey? Parent { get; set; }

	public string Name { get; set; } = "";
}

/// <summary>A projection target of joined queries: a plain constructor call, so the selector is translated on the server.</summary>
public sealed record GoldenPair(int Id, string? Text);
