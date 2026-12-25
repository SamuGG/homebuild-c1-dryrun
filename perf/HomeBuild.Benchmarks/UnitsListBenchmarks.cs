using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Api.Modules.Sales;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Benchmarks;

/// <summary>
/// The reads behind the catalogue's pages, before and after each change, from the seeded database: perf/bench.sh sets the connection.
/// Compare the allocated bytes: on a Mac the times include about 14 ms from Docker Desktop for each large answer (docs/performance.md).
/// </summary>
/// <remarks>The queries are copies, so that the old ones can still run. Change them here when the endpoints' queries change.</remarks>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class UnitsListBenchmarks
{
    private readonly TenantContext tenant = new() { TenantId = Guid.Parse("0199a4f0-0000-7000-8004-000000000001") };
    private DbContextOptions<CatalogueDbContext> catalogueOptions = null!;
    private DbContextOptions<SalesDbContext> salesOptions = null!;
    private DevelopmentId development;
    private DevelopmentId[] developments = null!;
    private UnitId[] ids = null!;

    [GlobalSetup]
    public async Task ConnectAsync()
    {
        catalogueOptions = Options<CatalogueDbContext>();
        salesOptions = Options<SalesDbContext>();
        await using var db = new CatalogueDbContext(catalogueOptions, tenant);
        developments = await db.Developments.OrderBy(d => d.Id).Select(d => d.Id).ToArrayAsync();
        development = developments[0];
        ids = await db.Units.Where(u => u.DevelopmentId == development).Select(u => u.Id).ToArrayAsync();
        if (await CountsFromEveryHome() != await CountsInOneQuery())
        {
            throw new InvalidOperationException("The two ways of counting disagree.");
        }
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Homes")]
    public async Task<int> WholeUnits()
    {
        await using var db = new CatalogueDbContext(catalogueOptions, tenant);
        return (await db.Units.Where(u => u.DevelopmentId == development).OrderBy(u => u.PlotNumber).ToListAsync()).Count;
    }

    [Benchmark, BenchmarkCategory("Homes")]
    public async Task<int> WholeUnitsUntracked()
    {
        await using var db = new CatalogueDbContext(catalogueOptions, tenant);
        return (await db.Units.AsNoTracking().Where(u => u.DevelopmentId == development).OrderBy(u => u.PlotNumber).ToListAsync()).Count;
    }

    [Benchmark, BenchmarkCategory("Homes")]
    public async Task<int> FourColumns()
    {
        await using var db = new CatalogueDbContext(catalogueOptions, tenant);
        return (await db.Units.Where(u => u.DevelopmentId == development).OrderBy(u => u.PlotNumber)
            .Select(u => new { u.Id, u.PlotNumber, u.Price.Amount, u.Price.Currency }).ToListAsync()).Count;
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Statuses")]
    public async Task<int> WholeStatuses()
    {
        await using var db = new SalesDbContext(salesOptions, tenant);
        return (await db.Units.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Status)).Count;
    }

    [Benchmark, BenchmarkCategory("Statuses")]
    public async Task<int> TwoColumnStatuses()
    {
        await using var db = new SalesDbContext(salesOptions, tenant);
        return (await db.Units.Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.Status }).ToDictionaryAsync(u => u.Id, u => u.Status)).Count;
    }

    /// <summary>What the list page made the API read for its counts: every development's homes and their statuses.</summary>
    [Benchmark(Baseline = true), BenchmarkCategory("Counts")]
    public async Task<int> CountsFromEveryHome()
    {
        var available = 0;
        foreach (var id in developments)
        {
            await using var catalogue = new CatalogueDbContext(catalogueOptions, tenant);
            var homes = await catalogue.Units.Where(u => u.DevelopmentId == id).OrderBy(u => u.PlotNumber)
                .Select(u => new { u.Id, u.PlotNumber, u.Price.Amount, u.Price.Currency }).ToListAsync();
            var homeIds = homes.Select(u => u.Id).ToArray();
            await using var sales = new SalesDbContext(salesOptions, tenant);
            var statuses = await sales.Units.Where(u => homeIds.Contains(u.Id)).Select(u => new { u.Id, u.Status }).ToDictionaryAsync(u => u.Id, u => u.Status);
            available += homes.Count(u => statuses.GetValueOrDefault(u.Id) == UnitStatus.Available);
        }

        return available;
    }

    [Benchmark, BenchmarkCategory("Counts")]
    public async Task<int> CountsInOneQuery()
    {
        await using var db = new SalesDbContext(salesOptions, tenant);
        return (await db.Units.Where(u => u.Status == UnitStatus.Available).GroupBy(u => u.DevelopmentId)
            .Select(g => new { g.Key, Available = g.Count() }).ToListAsync()).Sum(c => c.Available);
    }

    // As the modules configure their contexts: the retries buffer every row, so they're part of the cost.
    private DbContextOptions<T> Options<T>() where T : DbContext => new DbContextOptionsBuilder<T>()
        .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__HomeBuild"), npgsql => npgsql.EnableRetryOnFailure())
        .UseSnakeCaseNamingConvention()
        .AddInterceptors(new TenantTransactionInterceptor(tenant), new TenantCommandInterceptor(tenant))
        .Options;
}