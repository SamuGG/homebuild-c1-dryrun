using BenchmarkDotNet.Attributes;

using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Api.Modules.Sales;
using HomeBuild.Api.Tenancy;
using HomeBuild.Domain;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Benchmarks;

/// <summary>
/// The two reads behind a development's units (250 homes), from the seeded database: perf/bench.sh sets the connection. Its time
/// includes PostgreSQL's (under 1 ms), the same for each; its allocated bytes are ours alone.
/// </summary>
[MemoryDiagnoser]
public class UnitsListBenchmarks
{
    private readonly TenantContext tenant = new() { TenantId = Guid.Parse("0199a4f0-0000-7000-8004-000000000001") };
    private DbContextOptions<CatalogueDbContext> catalogueOptions = null!;
    private DbContextOptions<SalesDbContext> salesOptions = null!;
    private DevelopmentId development;
    private UnitId[] ids = null!;

    [GlobalSetup]
    public async Task ConnectAsync()
    {
        catalogueOptions = Options<CatalogueDbContext>();
        salesOptions = Options<SalesDbContext>();
        await using var db = new CatalogueDbContext(catalogueOptions, tenant);
        development = await db.Developments.OrderBy(d => d.Id).Select(d => d.Id).FirstAsync();
        ids = await db.Units.Where(u => u.DevelopmentId == development).Select(u => u.Id).ToArrayAsync();
    }

    [Benchmark(Baseline = true)]
    public async Task<int> WholeUnits()
    {
        await using var db = new CatalogueDbContext(catalogueOptions, tenant);
        return (await db.Units.Where(u => u.DevelopmentId == development).OrderBy(u => u.PlotNumber).ToListAsync()).Count;
    }

    [Benchmark]
    public async Task<int> WholeUnitsUntracked()
    {
        await using var db = new CatalogueDbContext(catalogueOptions, tenant);
        return (await db.Units.AsNoTracking().Where(u => u.DevelopmentId == development).OrderBy(u => u.PlotNumber).ToListAsync()).Count;
    }

    [Benchmark]
    public async Task<int> FourColumns()
    {
        await using var db = new CatalogueDbContext(catalogueOptions, tenant);
        return (await db.Units.Where(u => u.DevelopmentId == development).OrderBy(u => u.PlotNumber)
            .Select(u => new { u.Id, u.PlotNumber, u.Price.Amount, u.Price.Currency }).ToListAsync()).Count;
    }

    [Benchmark]
    public async Task<int> WholeStatuses()
    {
        await using var db = new SalesDbContext(salesOptions, tenant);
        return (await db.Units.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Status)).Count;
    }

    [Benchmark]
    public async Task<int> TwoColumnStatuses()
    {
        await using var db = new SalesDbContext(salesOptions, tenant);
        return (await db.Units.Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.Status }).ToDictionaryAsync(u => u.Id, u => u.Status)).Count;
    }

    // As the modules configure their contexts: the retries buffer every row, so they're part of the cost.
    private DbContextOptions<T> Options<T>() where T : DbContext => new DbContextOptionsBuilder<T>()
        .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__HomeBuild"), npgsql => npgsql.EnableRetryOnFailure())
        .UseSnakeCaseNamingConvention()
        .AddInterceptors(new TenantTransactionInterceptor(tenant), new TenantCommandInterceptor(tenant))
        .Options;
}