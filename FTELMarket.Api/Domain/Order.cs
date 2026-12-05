namespace FTELMarket.Api.Domain;

public class Order
{
    public Guid Id { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public Guid CustomerId { get; set; }
    public virtual Customer? Customer { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; }
    public virtual ICollection<OrderLine> Lines { get; set; } = new List<OrderLine>();
}