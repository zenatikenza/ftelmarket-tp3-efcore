using System.Diagnostics;
using EFCore.BulkExtensions;
using FTELMarket.Api.Data;
using FTELMarket.Api.Domain;
using FTELMarket.Api.Performance;
using FTELMarket.Api.Performance.Lab;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FTELMarket.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class LabController(
    FtelMarketDbContext context,
    LabBench bench,
    DataSeeder seeder
) : ControllerBase
{
    [HttpPost("reseed")]
    public async Task<IActionResult> Reseed()
    {
        context.Database.SetCommandTimeout(300);
        await seeder.SeedAsync(reset: true, CancellationToken.None);

        return Ok(new
        {
            Categories = await context.Categories.CountAsync(),
            Sellers = await context.Sellers.CountAsync(),
            Products = await context.Products.CountAsync(),
            Reviews = await context.Reviews.CountAsync(),
            Customers = await context.Customers.CountAsync(),
            Orders = await context.Orders.CountAsync(),
            OrderLines = await context.OrderLines.CountAsync()
        });
    }
    

    [HttpGet("insertions")]
    public async Task<IActionResult> CompareInsertions(CancellationToken cancellationToken)
    {
        static List<BulkTestItem> GenerateItems(int count) =>
            Enumerable.Range(1, count)
                .Select(i => new BulkTestItem
                {
                    Code = $"CODE-{i:D6}",
                    Label = $"Article de test numero {i}",
                    Value = i * 1.5m,
                    CreatedAt = DateTime.UtcNow
                })
                .ToList();

        async Task TruncateAsync()
        {
            context.ChangeTracker.Clear();
            await context.Database.ExecuteSqlRawAsync(
                "TRUNCATE TABLE \"BulkTestItems\" RESTART IDENTITY;",
                cancellationToken
            );
        }

        // (a) AddAsync + SaveChangesAsync dans une boucle (limite a 1 000 lignes)
        await TruncateAsync();
        var itemsA = GenerateItems(1_000);
        var sw = Stopwatch.StartNew();
        foreach (var item in itemsA)
        {
            await context.BulkTestItems.AddAsync(item, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
        }
        sw.Stop();
        var timeA = sw.ElapsedMilliseconds;

        // (b1) AddAsync dans une boucle + un seul SaveChangesAsync (20 000 lignes)
        await TruncateAsync();
        var itemsB1 = GenerateItems(20_000);
        sw.Restart();
        foreach (var item in itemsB1)
        {
            await context.BulkTestItems.AddAsync(item, cancellationToken);
        }
        await context.SaveChangesAsync(cancellationToken);
        sw.Stop();
        var timeB1 = sw.ElapsedMilliseconds;

        // (b2) AddRangeAsync + un seul SaveChangesAsync (20 000 lignes)
        await TruncateAsync();
        var itemsB2 = GenerateItems(20_000);
        sw.Restart();
        await context.BulkTestItems.AddRangeAsync(itemsB2, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        sw.Stop();
        var timeB2 = sw.ElapsedMilliseconds;

        // (c) BulkInsertAsync + un seul SaveChangesAsync (20 000 lignes)
        await TruncateAsync();
        var itemsC = GenerateItems(20_000);
        sw.Restart();
        await context.BulkInsertAsync(itemsC, cancellationToken: cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        sw.Stop();
        var timeC = sw.ElapsedMilliseconds;

        await TruncateAsync();

        return Ok(new
        {
            StrategyA_AddAndSaveInLoop_1000Rows_Ms = timeA,
            StrategyB1_AddInLoopThenSingleSave_20000Rows_Ms = timeB1,
            StrategyB2_AddRangeThenSingleSave_20000Rows_Ms = timeB2,
            StrategyC_BulkInsert_20000Rows_Ms = timeC
        });
    }

    private static bool EstEnPromo(Product p) => p.Stock < 10;

    public IEnumerable<Product> GetAllWithStock()
    {
        return context.Products.Where(p => p.Stock > 0);
    }

    [HttpGet("queryable-vs-enumerable")]
    public async Task<IActionResult> CompareQueryableVsEnumerable(CancellationToken cancellationToken)
    {
        await bench.WarmupAsync(cancellationToken);

        // 6.1 Liste (IEnumerable) vs IQueryable
        int count61A = 0;
        var run61A = await bench.RunAsync(async () =>
        {
            IEnumerable<Product> productsA = await context.Products.ToListAsync(cancellationToken);
            var expensiveA = productsA.Where(p => p.Price > 1500).ToList();
            count61A = expensiveA.Count;
        });

        int count61B = 0;
        var run61B = await bench.RunAsync(async () =>
        {
            IQueryable<Product> productsB = context.Products;
            var expensiveB = await productsB.Where(p => p.Price > 1500).ToListAsync(cancellationToken);
            count61B = expensiveB.Count;
        });

        // 6.2 Enumerable vs Queryable (Count)
        int count62Bad = 0;
        var run62Bad = await bench.RunAsync(() =>
        {
            count62Bad = context.Products
                .Where(p => p.Price > 1500)
                .AsEnumerable()
                .Count(p => p.Stock > 0);
            return Task.CompletedTask;
        });

        int count62Good = 0;
        var run62Good = await bench.RunAsync(async () =>
        {
            count62Good = await context.Products
                .Where(p => p.Price > 1500 && p.Stock > 0)
                .CountAsync(cancellationToken);
        });

        // 6.3 ToList vs AsEnumerable
        var run63Test1 = await bench.RunAsync(() =>
        {
            var test1 = GetAllWithStock();
            return Task.CompletedTask;
        });

        int count63Test2 = 0;
        var run63Test2 = await bench.RunAsync(() =>
        {
            var test2 = GetAllWithStock().ToList();
            count63Test2 = test2.Count;
            return Task.CompletedTask;
        });

        int count63Test3 = 0;
        var run63Test3 = await bench.RunAsync(() =>
        {
            var test3 = context.Products.AsEnumerable()
                .Where(p => p.Stock > 0)
                .ToList();
            count63Test3 = test3.Count;
            return Task.CompletedTask;
        });

        int count63Test4 = 0;
        var run63Test4 = await bench.RunAsync(() =>
        {
            var test4 = context.Products.ToList()
                .Where(p => p.Stock > 0)
                .ToList();
            count63Test4 = test4.Count;
            return Task.CompletedTask;
        });

        // 6.4 Methodes et proprietes calculees C# dans Where
        string q9Result;
        try
        {
            var listQ9 = await context.Products
                .Where(p => EstEnPromo(p))
                .ToListAsync(cancellationToken);
            q9Result = $"Succes ({listQ9.Count})";
        }
        catch (Exception ex)
        {
            q9Result = $"{ex.GetType().Name}: {ex.Message}";
        }

        string q10Result;
        try
        {
            var listQ10 = await context.Products
                .Where(p => p.EstEnPromo)
                .ToListAsync(cancellationToken);
            q10Result = $"Succes ({listQ10.Count})";
        }
        catch (Exception ex)
        {
            q10Result = $"{ex.GetType().Name}: {ex.Message}";
        }

        return Ok(new
        {
            Section61_Enumerable = new { Count = count61A, run61A.ElapsedMs, run61A.AllocatedMo, Sql = run61A.SqlStatements },
            Section61_Queryable = new { Count = count61B, run61B.ElapsedMs, run61B.AllocatedMo, Sql = run61B.SqlStatements },
            Section62_AsEnumerable = new { Count = count62Bad, run62Bad.ElapsedMs, run62Bad.AllocatedMo, Sql = run62Bad.SqlStatements },
            Section62_PureSql = new { Count = count62Good, run62Good.ElapsedMs, run62Good.AllocatedMo, Sql = run62Good.SqlStatements },
            Section63_Test1_Deferred = new { run63Test1.SqlQueryCount, run63Test1.ElapsedMs },
            Section63_Test2_Materialized = new { Count = count63Test2, run63Test2.SqlQueryCount, run63Test2.ElapsedMs, Sql = run63Test2.SqlStatements },
            Section63_Test3_AsEnumerable = new { Count = count63Test3, run63Test3.ElapsedMs, run63Test3.AllocatedMo, Sql = run63Test3.SqlStatements },
            Section63_Test4_ToList = new { Count = count63Test4, run63Test4.ElapsedMs, run63Test4.AllocatedMo, Sql = run63Test4.SqlStatements },
            Section64_Q9_Method = q9Result,
            Section64_Q10_ComputedProperty = q10Result
        });
    }
    [HttpGet("loading-strategies")]
    public async Task<IActionResult> CompareLoadingStrategies(CancellationToken cancellationToken)
    {
        await bench.WarmupAsync(cancellationToken);

        // 7.1 Lazy loading (probleme N+1 sur 200 produits)
        var lazyRun = await bench.RunAsync(async () =>
        {
            var products = await context.Products.Take(200).ToListAsync(cancellationToken);
            foreach (var p in products)
            {
                _ = $"{p.Name} - {p.Category?.Name} - {p.Seller?.CompanyName} - {p.Reviews.Count} avis";
            }
        });

        // 7.2 Eager loading avec Include (sur 200 produits)
        var eagerRun = await bench.RunAsync(async () =>
        {
            var products = await context.Products
                .Include(p => p.Category)
                .Include(p => p.Seller)
                .Include(p => p.Reviews)
                .Take(200)
                .ToListAsync(cancellationToken);

            foreach (var p in products)
            {
                _ = $"{p.Name} - {p.Category?.Name} - {p.Seller?.CompanyName} - {p.Reviews.Count} avis";
            }
        });

        // 7.3 Explicit loading (sur 1 produit comme demande en 7.3)
        var explicitRun = await bench.RunAsync(async () =>
        {
            var product = await context.Products.FirstAsync(cancellationToken);
            await context.Entry(product).Reference(p => p.Category).LoadAsync(cancellationToken);
            await context.Entry(product).Reference(p => p.Seller).LoadAsync(cancellationToken);
            await context.Entry(product).Collection(p => p.Reviews).LoadAsync(cancellationToken);
        });

        // 7.4 Projection Select (sur 200 produits)
        var projectionRun = await bench.RunAsync(async () =>
        {
            var dtos = await context.Products
                .Select(p => new
                {
                    p.Id,
                    p.Name,
                    SellerName = p.Seller != null ? p.Seller.CompanyName : null,
                    CategoryName = p.Category != null ? p.Category.Name : null,
                    ReviewCount = p.Reviews.Count,
                    AverageRating = p.Reviews.Average(r => (double?)r.Rating)
                })
                .Take(200)
                .ToListAsync(cancellationToken);

            foreach (var p in dtos)
            {
                _ = $"{p.Name} - {p.CategoryName} - {p.SellerName} - {p.ReviewCount} avis - {p.AverageRating}";
            }
        });

        return Ok(new
        {
            LazyLoading = new { lazyRun.SqlQueryCount, lazyRun.ElapsedMs, lazyRun.ColumnsFetched, lazyRun.AllocatedMo, FirstQueries = lazyRun.SqlStatements.Take(4) },
            EagerInclude = new { eagerRun.SqlQueryCount, eagerRun.ElapsedMs, eagerRun.ColumnsFetched, eagerRun.AllocatedMo, Sql = eagerRun.SqlStatements },
            ExplicitLoading = new { explicitRun.SqlQueryCount, explicitRun.ElapsedMs, explicitRun.ColumnsFetched, explicitRun.AllocatedMo, Sql = explicitRun.SqlStatements },
            ProjectionSelect = new { projectionRun.SqlQueryCount, projectionRun.ElapsedMs, projectionRun.ColumnsFetched, projectionRun.AllocatedMo, Sql = projectionRun.SqlStatements }
        });
    }
    // Section 8 : Explosion cartesienne & AsSplitQuery
    [HttpGet("split-query")]
    public async Task<IActionResult> CompareSplitQuery(CancellationToken cancellationToken)
    {
        await bench.WarmupAsync(cancellationToken);

        int ordersSingle = 0;
        var singleRun = await bench.RunAsync(async () =>
        {
            var orders = await context.Orders.Take(10_000)
                .Include(o => o.Lines)
                    .ThenInclude(l => l.Product)
                        .ThenInclude(p => p!.Reviews)
                .ToListAsync(cancellationToken);
            ordersSingle = orders.Count;
        });

        int ordersSplit = 0;
        var splitRun = await bench.RunAsync(async () =>
        {
            var orders = await context.Orders.Take(10_000)
                .Include(o => o.Lines)
                    .ThenInclude(l => l.Product)
                        .ThenInclude(p => p!.Reviews)
                .AsSplitQuery()
                .ToListAsync(cancellationToken);
            ordersSplit = orders.Count;
        });

        return Ok(new
        {
            SingleQuery = new { OrdersCount = ordersSingle, singleRun.SqlQueryCount, singleRun.ElapsedMs, singleRun.AllocatedMo, singleRun.ColumnsFetched, Sql = singleRun.SqlStatements },
            SplitQuery = new { OrdersCount = ordersSplit, splitRun.SqlQueryCount, splitRun.ElapsedMs, splitRun.AllocatedMo, Sql = splitRun.SqlStatements }
        });
    }

    // Section 9 : Suivi des entites (AsNoTracking)
    [HttpGet("tracking")]
    public async Task<IActionResult> CompareTracking(CancellationToken cancellationToken)
    {
        await bench.WarmupAsync(cancellationToken);

        var trackedRun = await bench.RunAsync(async () =>
        {
            _ = await context.Products.Take(50_000).ToListAsync(cancellationToken);
        });

        var noTrackingRun = await bench.RunAsync(async () =>
        {
            _ = await context.Products.AsNoTracking().Take(50_000).ToListAsync(cancellationToken);
        });

        // Verification Q19 : SaveChanges apres AsNoTracking
        var detachedProduct = await context.Products.AsNoTracking().FirstAsync(cancellationToken);
        var originalStock = detachedProduct.Stock;
        detachedProduct.Stock = originalStock + 1;
        var modifiedEntriesBeforeSave = context.ChangeTracker.Entries()
            .Count(e => e.State == EntityState.Modified);
        var affectedRowsOnSave = await context.SaveChangesAsync(cancellationToken);
        bench.Isolate();

        // Verification Q20 : LazyLoading apres AsNoTracking
        string q20Behavior;
        try
        {
            var untrackedWithNav = await context.Products.AsNoTracking().FirstAsync(cancellationToken);
            var catName = untrackedWithNav.Category?.Name;
            q20Behavior = catName is null
                ? "Navigation null (aucune requete lazy loading declenchee)"
                : $"Charge : {catName}";
        }
        catch (Exception ex)
        {
            q20Behavior = $"{ex.GetType().Name}: {ex.Message}";
        }

        return Ok(new
        {
            Tracked_50k = new { trackedRun.ElapsedMs, trackedRun.AllocatedMo, trackedRun.SqlQueryCount },
            NoTracking_50k = new { noTrackingRun.ElapsedMs, noTrackingRun.AllocatedMo, noTrackingRun.SqlQueryCount },
            Q19_ModifiedEntriesDetected = modifiedEntriesBeforeSave,
            Q19_AffectedRowsOnSaveChanges = affectedRowsOnSave,
            Q20_LazyLoadingOnNoTracking = q20Behavior
        });
    }

    // Section 10 : Pagination correcte vs pagination en memoire
    [HttpGet("pagination")]
    public async Task<IActionResult> ComparePagination(CancellationToken cancellationToken)
    {
        await bench.WarmupAsync(cancellationToken);
        var page = 0;

        var badRun = await bench.RunAsync(async () =>
        {
            var pageBad = (await context.Products.ToListAsync(cancellationToken))
                .Skip(20 * page).Take(20).ToList();
            _ = pageBad.Count;
        });

        var goodRun = await bench.RunAsync(async () =>
        {
            var pageGood = await context.Products
                .OrderBy(p => p.Id)
                .Skip(20 * page).Take(20)
                .ToListAsync(cancellationToken);
            _ = pageGood.Count;
        });

        return Ok(new
        {
            PageBad_InMemory = new { badRun.ElapsedMs, badRun.AllocatedMo, badRun.SqlQueryCount, Sql = badRun.SqlStatements },
            PageGood_InDatabase = new { goodRun.ElapsedMs, goodRun.AllocatedMo, goodRun.SqlQueryCount, Sql = goodRun.SqlStatements }
        });
    }
}