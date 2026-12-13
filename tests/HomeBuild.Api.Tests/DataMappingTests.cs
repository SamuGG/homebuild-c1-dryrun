using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Api.Modules.Sales;
using HomeBuild.Domain;

using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Tests;

/// <summary>Data mapping: migrations, schemas and the fixed rows.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class DataMappingTests(PostgresFixture postgres)
{
    private static readonly DevelopmentId Riverside = new(Guid.Parse("0199a4f0-0000-7000-8000-000000000001"));

    private static CatalogueDbContext Catalogue(string cs) => new(new DbContextOptionsBuilder<CatalogueDbContext>().UseNpgsql(cs).UseSnakeCaseNamingConvention().Options);

    private static SalesDbContext Sales(string cs) => new(new DbContextOptionsBuilder<SalesDbContext>().UseNpgsql(cs).UseSnakeCaseNamingConvention().Options);

    [Test]
    public async Task Unit_round_trips_with_money_and_specification(CancellationToken cancellationToken)
    {
        var cs = await postgres.NewDatabaseAsync();
        var spec = new UnitSpecification(3, 2, Balcony: true, ["oak floors", "quartz worktops"]);
        var unit = AUnit().InDevelopment(Riverside).Plot(42).PricedAt(312_500.50m).WithSpecification(spec).Build();
        await using (var db = Catalogue(cs))
        {
            db.Units.Add(unit);
            await db.SaveChangesAsync(cancellationToken);
        }

        await using var read = Catalogue(cs);
        var loaded = await read.Units.SingleAsync(u => u.Id == unit.Id, cancellationToken);

        await Assert.That(loaded.Price).IsEqualTo(Pounds(312_500.50m));
        await Assert.That(loaded.DevelopmentId).IsEqualTo(Riverside);
        await Assert.That(loaded.PlotNumber).IsEqualTo(42);
        await Assert.That(loaded.Specification).IsNotNull();
        await Assert.That((loaded.Specification.Bedrooms, loaded.Specification.Bathrooms, loaded.Specification.Balcony)).IsEqualTo((3, 2, true));
        await Assert.That(loaded.Specification.Finishes).IsEquivalentTo(["oak floors", "quartz worktops"]);
    }

    [Test]
    public async Task Reservation_round_trips_with_state(CancellationToken cancellationToken)
    {
        var cs = await postgres.NewDatabaseAsync();
        var now = Now;
        var reservation = AReservation().ForUnit(AUnit().InDevelopment(Riverside).Plot(43)).Cancelled().Build();
        await using (var db = Sales(cs))
        {
            db.Reservations.Add(reservation);
            await db.SaveChangesAsync(cancellationToken);
        }

        await using var read = Sales(cs);
        var loaded = await read.Reservations.SingleAsync(r => r.Id == reservation.Id, cancellationToken);

        await Assert.That(loaded.State).IsEqualTo(new Cancelled(now.AddHours(1)));
        await Assert.That(loaded.ExpiresAt).IsEqualTo(now.AddDays(7));
        await Assert.That(loaded.Deposit).IsEqualTo(Pounds(1_000m));
        await Assert.That(loaded.BuyerId).IsEqualTo(reservation.BuyerId);
        await Assert.That(await read.Database.SqlQuery<string>($"SELECT status AS \"Value\" FROM sales.reservations").SingleAsync(cancellationToken)).IsEqualTo("cancelled");
    }

    [Test]
    public async Task Development_round_trips(CancellationToken cancellationToken)
    {
        var cs = await postgres.NewDatabaseAsync();
        var development = ADevelopment().Named("Hillside Rise").WithPercentageDeposit().Build();
        await using (var db = Catalogue(cs))
        {
            db.Developments.Add(development);
            await db.SaveChangesAsync(cancellationToken);
        }

        await using var read = Catalogue(cs);
        var loaded = await read.Developments.SingleAsync(d => d.Id == development.Id, cancellationToken);

        await Assert.That((loaded.Name, loaded.DepositStrategy)).IsEqualTo(("Hillside Rise", "percentage"));
    }

    [Test]
    public async Task Domain_assembly_does_not_reference_EF_Core()
    {
        await Assert.That(typeof(Money).Assembly.GetReferencedAssemblies()).DoesNotContain(a => a.Name?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true);
    }

    [Test]
    public async Task Each_module_uses_its_own_schema()
    {
        var cs = await postgres.NewDatabaseAsync();
        await using var catalogue = Catalogue(cs);
        await using var sales = Sales(cs);

        foreach (var type in catalogue.Model.GetEntityTypes())
        {
            await Assert.That(type.GetSchema()).IsEqualTo("catalogue");
        }

        foreach (var type in sales.Model.GetEntityTypes())
        {
            await Assert.That(type.GetSchema()).IsEqualTo("sales");
        }
    }
}