using System.Globalization;
using System.Net;
using System.Text.Json;

using HomeBuild.Api.Modules.Sales;
using HomeBuild.Domain;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>What a buyer reads when a deposit is refused, and that the minimum it names is one we accept.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class DepositMessageTests(PostgresFixture postgres)
{
    // Orchard Fields plot 1: its development uses the percentage strategy.
    private const string OrchardPlot1 = "0199a4f0-0000-7000-8001-000000000004";

    private static readonly ReservationPolicy Policy = new(MinimumDeposit, HoldPeriod);

    private static object Body(decimal deposit) => new { buyerId = Guid.CreateVersion7(), deposit, currency = "GBP" };

    private static async Task PriceAsync(ApiFactory api, decimal price, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(api.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("UPDATE sales.units SET price_amount = @price WHERE id = @id", connection);
        command.Parameters.AddWithValue("price", price);
        command.Parameters.AddWithValue("id", Guid.Parse(OrchardPlot1));
        await Assert.That(await command.ExecuteNonQueryAsync(cancellationToken)).IsEqualTo(1);
    }

    [Test]
    public async Task Refused_deposit_names_the_limits_in_pounds_on_a_Spanish_machine(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        await PriceAsync(api, 436_000m, cancellationToken);
        using var client = api.CreateClient();
        // The test server keeps the test's execution context, so the endpoint runs in this culture.
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es-ES");

        using var response = await client.PostAsJsonAsync($"/v1/units/{OrchardPlot1}/reservations", Body(5_000m), cancellationToken);

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.UnprocessableEntity);
        var problem = JsonElement.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        await Assert.That(problem.GetProperty("detail").GetString()).IsEqualTo("The deposit must be between £21,800 and £436,000.");
        await Assert.That(problem.GetProperty("minimum").GetDecimal()).IsEqualTo(21_800m); // for programs: still a number
        await Assert.That(problem.GetProperty("maximum").GetDecimal()).IsEqualTo(436_000m);
    }

    [Test]
    public async Task Percentage_minimum_is_rounded_up_to_the_penny()
    {
        // 5% of £249,999.85 is £12,499.9925: a buyer can't pay that, and £12,499.99 would be less than 5%.
        var minimum = new PercentageMinimumDeposit().MinimumFor(AUnit().PricedAt(249_999.85m).Build(), Policy);

        await Assert.That(minimum).IsEqualTo(Pounds(12_500m));
    }

    [Test]
    [Arguments(12_500, true)]
    [Arguments(12_499.99, false)]
    public async Task The_minimum_named_is_accepted_and_a_penny_less_is_not(decimal deposit, bool accepted)
    {
        var unit = AUnit().PricedAt(249_999.85m).Build();

        var result = unit.Reserve(BuyerId.New(), Pounds(deposit), Policy with { MinimumDeposit = new PercentageMinimumDeposit().MinimumFor(unit, Policy) }, Now);

        await Assert.That(result.Value is Reserved).IsEqualTo(accepted);
    }
}