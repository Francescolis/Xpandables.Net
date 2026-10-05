using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace System.Data.Benchmarks.SqlServer;

[DataRecord]
[Table("Orders", Schema = "dbo")]
public sealed class Order
{
	[Key]
	public Guid Id { get; set; }
	public int CustomerId { get; set; }
	public string Reference { get; set; } = string.Empty;
	public decimal Amount { get; set; }
	public string Status { get; set; } = string.Empty;
	public DateTime CreatedOn { get; set; }
	public DateTime? UpdatedOn { get; set; }
	public string? Note { get; set; }
}

public sealed record OrderSummary(Guid Id, string Reference, decimal Amount);

[DataRecord]
[Table("OrderLog", Schema = "dbo")]
public sealed class OrderLog
{
	[Key, DatabaseGenerated(DatabaseGeneratedOption.Identity)]
	public int Id { get; set; }
	public Guid OrderId { get; set; }
	public string Message { get; set; } = string.Empty;
	public DateTime CreatedOn { get; set; }
}
