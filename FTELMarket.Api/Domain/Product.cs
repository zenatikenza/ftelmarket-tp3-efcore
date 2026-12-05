namespace FTELMarket.Api.Domain;

public class Product
{
    public int Id { get; set; }
    public Guid? ExternalId { get; set; }
    public string? Reference { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal Price { get; set; }
    public int Stock { get; set; }

    public int CategoryId { get; set; }
    public virtual Category? Category { get; set; }

    public int? SellerId { get; set; }
    public virtual Seller? Seller { get; set; }

    public virtual ICollection<Review> Reviews { get; set; } = new List<Review>();
    public virtual ICollection<OrderLine> OrderLines { get; set; } = new List<OrderLine>();

    public DateTime CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public bool EstEnPromo => Stock < 10;
}