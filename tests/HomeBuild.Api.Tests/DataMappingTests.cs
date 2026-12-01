using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Api.Modules.Sales;
using HomeBuild.Domain;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Tests;

/// <summary>C3 Lab 1 acceptance tests.</summary>
public sealed class DataMappingTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly DevelopmentId Riverside = new(Guid.Parse("0199a4f0-0000-7000-8000-000000000001"));

    private static CatalogueDbContext Catalogue(string cs) => new(new DbContextOptionsBuilder<CatalogueDbContext>().UseNpgsql(cs).UseSnakeCaseNamingConvention().Options);

    private static SalesDbContext Sales(string cs) => new(new DbContextOptionsBuilder<SalesDbContext>().UseNpgsql(cs).UseSnakeCaseNamingConvention().Options);

    [Fact]
    public async Task Unit_round_trips_with_money_and_specification()
    {
        var cs = await postgres.NewDatabaseAsync();
        var spec = new UnitSpecification(3, 2, Balcony: true, ["oak floors", "quartz worktops"]);
        var unit = AUnit().InDevelopment(Riverside).Plot(42).PricedAt(312_500.50m).WithSpecification(spec).Build();
        await using (var db = Catalogue(cs))
        {
            db.Units.Add(unit);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = Catalogue(cs);
        var loaded = await read.Units.SingleAsync(u => u.Id == unit.Id, TestContext.Current.CancellationToken);

        Assert.Equal(Pounds(312_500.50m), loaded.Price);
        Assert.Equal(Riverside, loaded.DevelopmentId);
        Assert.Equal(42, loaded.PlotNumber);
        Assert.NotNull(loaded.Specification);
        Assert.Equal((3, 2, true), (loaded.Specification.Bedrooms, loaded.Specification.Bathrooms, loaded.Specification.Balcony));
        Assert.Equal(["oak floors", "quartz worktops"], loaded.Specification.Finishes);
    }

    [Fact]
    public async Task Reservation_round_trips_with_state()
    {
        var cs = await postgres.NewDatabaseAsync();
        var now = Now;
        var reservation = AReservation().ForUnit(AUnit().InDevelopment(Riverside).Plot(43)).Cancelled().Build();
        await using (var db = Sales(cs))
        {
            db.Reservations.Add(reservation);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = Sales(cs);
        var loaded = await read.Reservations.SingleAsync(r => r.Id == reservation.Id, TestContext.Current.CancellationToken);

        Assert.Equal(new Cancelled(now.AddHours(1)), loaded.State);
        Assert.Equal(now.AddDays(7), loaded.ExpiresAt);
        Assert.Equal(Pounds(1_000m), loaded.Deposit);
        Assert.Equal(reservation.BuyerId, loaded.BuyerId);
        Assert.Equal("cancelled", await read.Database.SqlQuery<string>($"SELECT status AS \"Value\" FROM sales.reservations").SingleAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Development_round_trips()
    {
        var cs = await postgres.NewDatabaseAsync();
        var development = ADevelopment().Named("Hillside Rise").WithPercentageDeposit().Build();
        await using (var db = Catalogue(cs))
        {
            db.Developments.Add(development);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = Catalogue(cs);
        var loaded = await read.Developments.SingleAsync(d => d.Id == development.Id, TestContext.Current.CancellationToken);

        Assert.Equal(("Hillside Rise", "percentage"), (loaded.Name, loaded.DepositStrategy));
    }

    [Fact]
    public void Domain_assembly_does_not_reference_EF_Core() =>
        Assert.DoesNotContain(typeof(Money).Assembly.GetReferencedAssemblies(),
            a => a.Name?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true);

    [Fact]
    public async Task Each_module_uses_its_own_schema()
    {
        var cs = await postgres.NewDatabaseAsync();
        await using var catalogue = Catalogue(cs);
        await using var sales = Sales(cs);

        Assert.All(catalogue.Model.GetEntityTypes(), t => Assert.Equal("catalogue", t.GetSchema()));
        Assert.All(sales.Model.GetEntityTypes(), t => Assert.Equal("sales", t.GetSchema()));
    }
}
