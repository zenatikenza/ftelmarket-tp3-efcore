using Bogus;
using EFCore.BulkExtensions;
using FTELMarket.Api.Data;
using FTELMarket.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace FTELMarket.Api.Performance;

/// <summary>
/// Peuple la base avec un jeu de donnees credible et volumineux.
/// </summary>
public sealed class DataSeeder(FtelMarketDbContext context)
{
    private const int BatchSize = 20_000;

    private const int BogusSeed = 8675309;

    public async Task SeedAsync(bool reset = false, CancellationToken cancellationToken = default)
    {
        if (!reset && await context.Sellers.AnyAsync(cancellationToken))
        {
            return;
        }

        await TruncateAllAsync(cancellationToken);

        Randomizer.Seed = new Random(BogusSeed);

        var volumes = SeedVolumes.Full;

        await SeedCategoriesAsync(volumes.Categories, cancellationToken);
        await SeedSellersAsync(volumes.Sellers, cancellationToken);
        await SeedProductsAsync(volumes.Products, volumes.Categories, volumes.Sellers, cancellationToken);
        await SeedReviewsAsync(volumes.Reviews, volumes.Products, cancellationToken);
        var customerIds = await SeedCustomersAsync(volumes.Customers, cancellationToken);
        var orderIds = await SeedOrdersAsync(volumes.Orders, customerIds, cancellationToken);
        await SeedOrderLinesAsync(volumes.OrderLines, orderIds, volumes.Products, cancellationToken);
        await RealignIdentitiesAsync(cancellationToken);
    }

    private Task TruncateAllAsync(CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlRawAsync(
            "TRUNCATE TABLE \"OrderLines\", \"Orders\", \"Reviews\", \"Products\", \"Customers\", \"Sellers\", \"Categories\" RESTART IDENTITY CASCADE;",
            cancellationToken
        );

    private Task RealignIdentitiesAsync(CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlRawAsync(
            """
            SELECT setval(pg_get_serial_sequence('"Categories"', 'Id'), (SELECT MAX("Id") FROM "Categories"));
            SELECT setval(pg_get_serial_sequence('"Sellers"', 'Id'), (SELECT MAX("Id") FROM "Sellers"));
            SELECT setval(pg_get_serial_sequence('"Products"', 'Id'), (SELECT MAX("Id") FROM "Products"));
            """,
            cancellationToken
        );

    private Task SeedCategoriesAsync(int count, CancellationToken cancellationToken)
    {
        var categories = BuildUniqueCategoryNames(count)
            .Select((name, index) => new Category { Id = index + 1, Name = name })
            .ToList();

        return BulkInsertInBatchesAsync(categories, KeepIdentity(), cancellationToken);
    }

    private Task SeedSellersAsync(int count, CancellationToken cancellationToken)
    {
        var faker = new Faker<Seller>("fr")
            .RuleFor(s => s.Id, f => f.IndexFaker + 1)
            .RuleFor(s => s.CompanyName, f => f.Company.CompanyName())
            .RuleFor(s => s.Country, f => f.Address.Country());

        return BulkInsertInBatchesAsync(faker.GenerateLazy(count), KeepIdentity(), cancellationToken);
    }

    private Task SeedProductsAsync(
        int count,
        int categoryCount,
        int sellerCount,
        CancellationToken cancellationToken
    )
    {
        var faker = new Faker<Product>("fr")
            .RuleFor(p => p.Id, f => f.IndexFaker + 1)
            .RuleFor(p => p.Reference, (_, p) => ProductReference(p.Id))
            .RuleFor(p => p.Name, f => f.Commerce.ProductName())
            .RuleFor(p => p.Description, f => f.Commerce.ProductDescription())
            .RuleFor(p => p.Price, f => f.Finance.Amount(1, 2000))
            .RuleFor(p => p.Stock, f => f.Random.Int(0, 500))
            .RuleFor(p => p.CreatedAt, f => f.Date.Past(3, DateTime.UtcNow))
            .RuleFor(p => p.CategoryId, f => f.Random.Int(1, categoryCount))
            .RuleFor(p => p.SellerId, f => f.Random.Int(1, sellerCount));

        return BulkInsertInBatchesAsync(faker.GenerateLazy(count), KeepIdentity(), cancellationToken);
    }

    private Task SeedReviewsAsync(int count, int productCount, CancellationToken cancellationToken)
    {
        var faker = new Faker<Review>("fr")
            .RuleFor(r => r.Rating, f => f.Random.Int(1, 5))
            .RuleFor(r => r.Comment, f => f.Rant.Review())
            .RuleFor(r => r.CreatedAt, f => f.Date.Past(2, DateTime.UtcNow))
            .RuleFor(r => r.ProductId, f => f.Random.Int(1, productCount));

        return BulkInsertInBatchesAsync(faker.GenerateLazy(count), cancellationToken: cancellationToken);
    }

    private async Task<List<Guid>> SeedCustomersAsync(
        int count,
        CancellationToken cancellationToken
    )
    {
        var customerIds = new List<Guid>(count);

        var faker = new Faker<Customer>("fr")
            .RuleFor(c => c.Id, f => f.Random.Guid())
            .RuleFor(c => c.FirstName, f => f.Name.FirstName())
            .RuleFor(c => c.LastName, f => f.Name.LastName())
            .RuleFor(c => c.Email, (f, c) => f.Internet.Email(c.FirstName, c.LastName))
            .RuleFor(c => c.City, f => f.Address.City())
            .RuleFor(c => c.UpdatedAt, f => f.Date.PastOffset(1, DateTimeOffset.UtcNow).ToUniversalTime())
            .FinishWith((_, c) => customerIds.Add(c.Id));

        var config = new BulkConfig { PropertiesToExclude = [nameof(Customer.FullName)] };

        await BulkInsertInBatchesAsync(faker.GenerateLazy(count), config, cancellationToken);

        return customerIds;
    }

    private async Task<List<Guid>> SeedOrdersAsync(
        int count,
        List<Guid> customerIds,
        CancellationToken cancellationToken
    )
    {
        var orderIds = new List<Guid>(count);

        var faker = new Faker<Order>("fr")
            .RuleFor(o => o.Id, f => f.Random.Guid())
            .RuleFor(o => o.OrderNumber, f => $"SEED-{f.IndexFaker + 1:D7}")
            .RuleFor(o => o.CustomerId, f => f.PickRandom(customerIds))
            .RuleFor(o => o.CreatedAt, f => f.Date.PastOffset(2, DateTimeOffset.UtcNow).ToUniversalTime())
            .RuleFor(o => o.Status, f => f.PickRandom(OrderStatuses))
            .RuleFor(o => o.UpdatedAt, (_, o) => o.CreatedAt)
            .FinishWith((_, o) => orderIds.Add(o.Id));

        await BulkInsertInBatchesAsync(faker.GenerateLazy(count), cancellationToken: cancellationToken);

        return orderIds;
    }

    private Task SeedOrderLinesAsync(
        int count,
        List<Guid> orderIds,
        int productCount,
        CancellationToken cancellationToken
    )
    {
        var faker = new Faker<OrderLine>("fr")
            .RuleFor(l => l.OrderId, f => f.PickRandom(orderIds))
            .RuleFor(l => l.ProductId, f => f.Random.Int(1, productCount))
            .RuleFor(l => l.ProductReference, (_, l) => ProductReference(l.ProductId!.Value))
            .RuleFor(l => l.Quantity, f => f.Random.Int(1, 5))
            .RuleFor(l => l.UnitPrice, f => f.Finance.Amount(1, 2000));

        return BulkInsertInBatchesAsync(faker.GenerateLazy(count), cancellationToken: cancellationToken);
    }

    private static readonly string[] OrderStatuses = ["EnAttente", "Validee", "Expediee", "Livree", "Annulee"];

    private static string ProductReference(int productId) => $"SEED-{productId:D6}";

    private static BulkConfig KeepIdentity() => new() { SqlBulkCopyOptions = SqlBulkCopyOptions.KeepIdentity };

    private async Task BulkInsertInBatchesAsync<T>(
        IEnumerable<T> items,
        BulkConfig? config = null,
        CancellationToken cancellationToken = default
    )
        where T : class
    {
        var buffer = new List<T>(BatchSize);

        foreach (var item in items)
        {
            buffer.Add(item);

            if (buffer.Count == BatchSize)
            {
                await context.BulkInsertAsync(buffer, config, cancellationToken: cancellationToken);
                buffer.Clear();
            }
        }

        if (buffer.Count > 0)
        {
            await context.BulkInsertAsync(buffer, config, cancellationToken: cancellationToken);
        }
    }

    private static List<string> BuildUniqueCategoryNames(int count)
    {
        var faker = new Faker("fr");
        var names = new List<string>(count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var attempt = 0; attempt < count * 50 && names.Count < count; attempt++)
        {
            var candidate = faker.Commerce.Categories(1)[0];

            if (seen.Add(candidate))
            {
                names.Add(candidate);
            }
        }

        var suffix = 1;

        while (names.Count < count)
        {
            var candidate = $"{faker.Commerce.Department()} {suffix++}";

            if (seen.Add(candidate))
            {
                names.Add(candidate);
            }
        }

        return names;
    }
}

public sealed record SeedVolumes(
    int Categories,
    int Sellers,
    int Products,
    int Reviews,
    int Customers,
    int Orders,
    int OrderLines
)
{
    /// <summary>Volumetrie du TP : environ 860 000 lignes.</summary>
    public static SeedVolumes Full { get; } =
        new(20, 500, 100_000, 500_000, 10_000, 50_000, 200_000);
}
