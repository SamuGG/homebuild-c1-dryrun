using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using HomeBuild.Api.Modules.Sales;
using HomeBuild.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C3 Lab 3: a unit is sold once, even across two API instances.</summary>
[Collection(nameof(SharedDatabase))]
public sealed class ConcurrencyTests(PostgresFixture postgres)
{
    private const string Plot2 = "/v1/units/0199a4f0-0000-7000-8001-000000000002/reservations";

    private static Task<HttpResponseMessage> Reserve(HttpClient client) =>
        client.PostAsJsonAsync(Plot2, new { buyerId = Guid.CreateVersion7(), deposit = 1_000m, currency = "GBP" }, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Exactly_one_of_twenty_parallel_reservations_wins()
    {
        // Two API instances over one database; 10 requests each (C2's limit is 10 per minute per instance here).
        await postgres.ResetSharedAsync();
        var database = postgres.SharedConnectionString;
        var app = await postgres.AppConnectionStringAsync(database);
        using var first = new ApiFactory(database, app);
        using var second = new ApiFactory(database, app);
        using var a = first.CreateClient();
        using var b = second.CreateClient();

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Reserve(i % 2 == 0 ? a : b)));

        var codes = responses.Select(r => r.StatusCode).ToList();
        TestContext.Current.SendDiagnosticMessage(string.Join(' ', codes.Select(c => (int)c)));
        Console.WriteLine("RACE>> " + string.Join(' ', codes.Select(c => (int)c)));
        Assert.Equal(1, codes.Count(c => c == HttpStatusCode.Created));
        Assert.All(codes.Where(c => c != HttpStatusCode.Created), c => Assert.Equal(HttpStatusCode.Conflict, c));
        foreach (var r in responses)
        {
            r.Dispose();
        }
    }

    [Fact]
    public async Task Second_active_reservation_violates_unique_index()
    {
        await postgres.ResetSharedAsync();
        var database = postgres.SharedConnectionString;
        var unitId = new UnitId(Guid.Parse("0199a4f0-0000-7000-8001-000000000002"));
        var now = DateTimeOffset.UtcNow;
        await using var db = new SalesDbContext(new DbContextOptionsBuilder<SalesDbContext>().UseNpgsql(database).UseSnakeCaseNamingConvention().Options);
        db.Reservations.Add(AReservation().ForUnitId(unitId).ReservedAt(now).Build());
        db.Reservations.Add(AReservation().ForUnitId(unitId).ReservedAt(now).Build());

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(TestContext.Current.CancellationToken));

        var postgresError = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, postgresError.SqlState);
        Assert.Equal("ix_reservations_unit_id", postgresError.ConstraintName);
    }

    // Another writer touches the unit between the API's read and its save, so xmin no longer matches.
    private sealed class TouchUnitBeforeSave(string connectionString) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var touch = new NpgsqlCommand("UPDATE sales.units SET status = status", connection);
            await touch.ExecuteNonQueryAsync(cancellationToken);
            return result;
        }
    }

    [Fact]
    public async Task Concurrency_conflict_returns_409()
    {
        await postgres.ResetSharedAsync();
        var database = postgres.SharedConnectionString;
        using var factory = new ApiFactory(database, await postgres.AppConnectionStringAsync(database), b => b.ConfigureServices(s =>
            s.ConfigureDbContext<SalesDbContext>(o => o.AddInterceptors(new TouchUnitBeforeSave(database)))));
        using var client = factory.CreateClient();

        using var response = await Reserve(client);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }
}
