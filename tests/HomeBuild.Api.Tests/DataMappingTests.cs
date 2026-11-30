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
        var unit = new Unit(UnitId.New(), Riverside, 42, new Money(312_500.50m, "GBP"), spec);
        await using (var db = Catalogue(cs))
        {
            db.Units.Add(unit);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = Catalogue(cs);
        var loaded = await read.Units.SingleAsync(u => u.Id == unit.Id, TestContext.Current.CancellationToken);

        Assert.Equal(new Money(312_500.50m, "GBP"), loaded.Price);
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
        var now = new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);
        var unit = new Unit(UnitId.New(), Riverside, 43, new Money(250_000m, "GBP"));
        var reservation = Assert.IsType<Reserved>(unit.Reserve(BuyerId.New(), new Money(1_000m, "GBP"), new Money(500m, "GBP"), TimeSpan.FromDays(7), now).Value).Reservation;
        reservation.Cancel(now.AddHours(1));
        await using (var db = Sales(cs))
        {
            db.Reservations.Add(reservation);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = Sales(cs);
        var loaded = await read.Reservations.SingleAsync(r => r.Id == reservation.Id, TestContext.Current.CancellationToken);

        Assert.Equal(new Cancelled(now.AddHours(1)), loaded.State);
        Assert.Equal(now.AddDays(7), loaded.ExpiresAt);
        Assert.Equal(new Money(1_000m, "GBP"), loaded.Deposit);
        Assert.Equal(reservation.BuyerId, loaded.BuyerId);
        Assert.Equal("cancelled", await read.Database.SqlQuery<string>($"SELECT status AS \"Value\" FROM sales.reservations").SingleAsync(TestContext.Current.CancellationToken));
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
