namespace FTELMarket.Api.Domain;

public class Customer
{
    public Guid Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string FullName { get; private set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; }
    public virtual ICollection<Order> Orders { get; set; } = new List<Order>();
}