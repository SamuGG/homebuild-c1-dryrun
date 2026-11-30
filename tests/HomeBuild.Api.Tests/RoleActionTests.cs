using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C4 Lab 4: the brief's table, one row per role and action. Filled from the brief before the code.</summary>
public sealed class RoleActionTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Riverside = "0199a4f0-0000-7000-8000-000000000001";
    private const string Unit = "0199a4f0-0000-7000-8001-000000000001";
    private static readonly Guid Owner = Guid.Parse(TestTokens.BuyerA);

    // "buyer" is the owning buyer; "other-buyer" is a buyer who doesn't own the reservation.
    public static TheoryData<string, string, int> Table => new()
    {
        { "admin", "create-development", 201 }, { "sales-agent", "create-development", 403 }, { "site-manager", "create-development", 403 }, { "buyer", "create-development", 403 },
        { "admin", "edit-development", 204 }, { "sales-agent", "edit-development", 403 }, { "site-manager", "edit-development", 403 }, { "buyer", "edit-development", 403 },
        { "buyer", "reserve-self", 201 }, { "sales-agent", "reserve-for-buyer", 201 }, { "buyer", "reserve-for-buyer", 400 }, { "sales-agent", "reserve-self", 400 },
        { "admin", "reserve-for-buyer", 403 }, { "site-manager", "reserve-for-buyer", 403 },
        { "buyer", "read", 200 }, { "other-buyer", "read", 404 }, { "sales-agent", "read", 200 }, { "admin", "read", 200 }, { "site-manager", "read", 403 },
        { "buyer", "cancel-held", 204 }, { "other-buyer", "cancel-held", 404 }, { "sales-agent", "cancel-held", 204 }, { "admin", "cancel-held", 204 }, { "site-manager", "cancel-held", 403 },
        { "buyer", "cancel-confirmed", 403 }, { "sales-agent", "cancel-confirmed", 204 }, { "admin", "cancel-confirmed", 204 }, { "site-manager", "cancel-confirmed", 403 },
        // C5 Lab 5: PUT /v2/units/{id}.
        { "admin", "edit-unit", 204 }, { "sales-agent", "edit-unit", 403 }, { "site-manager", "edit-unit", 403 }, { "buyer", "edit-unit", 403 },
        // C5 Lab 6: the staff board and the buyer's progress.
        { "admin", "view-board", 200 }, { "site-manager", "view-board", 200 }, { "sales-agent", "view-board", 403 }, { "buyer", "view-board", 403 },
        { "buyer", "my-progress", 200 }, { "admin", "my-progress", 403 }, { "sales-agent", "my-progress", 403 }, { "site-manager", "my-progress", 403 },
        { "buyer", "read-deposit", 200 }, { "other-buyer", "read-deposit", 404 }, { "admin", "read-deposit", 200 }, { "sales-agent", "read-deposit", 403 }, { "site-manager", "read-deposit", 403 },
    };

    private static string TokenFor(string role) => role switch
    {
        "buyer" => TestTokens.Access("buyer", Owner.ToString()),
        "other-buyer" => TestTokens.Access("buyer", TestTokens.OtherBuyer),
        _ => TestTokens.Access(role),
    };

    [Theory]
    [MemberData(nameof(Table))]
    public async Task Role_by_action(string role, string action, int expected)
    {
        await using var api = await postgres.NewApiAsync();
        var ct = TestContext.Current.CancellationToken;
        using var owner = api.CreateClient();
        owner.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TokenFor("buyer"));
        using var caller = api.CreateClient();
        caller.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TokenFor(role));

        // Reservation actions need the owning buyer's reservation first.
        Uri? reservation = null;
        if (action is "read" or "cancel-held" or "cancel-confirmed" or "read-deposit")
        {
            using var created = await owner.PostAsJsonAsync($"/v1/units/{Unit}/reservations", new { deposit = 1_000m, currency = "GBP" }, ct);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            reservation = created.Headers.Location;
            if (action == "cancel-confirmed")
            {
                // No confirm endpoint until C8: confirm it in the database (owner connection).
                await using var connection = new NpgsqlConnection(api.ConnectionString);
                await connection.OpenAsync(ct);
                await using var confirm = new NpgsqlCommand("UPDATE sales.reservations SET state = 'Confirmed|' || to_char(now() AT TIME ZONE 'UTC', 'YYYY-MM-DD\"T\"HH24:MI:SS\"+00:00\"')", connection);
                await confirm.ExecuteNonQueryAsync(ct);
            }
        }

        using var response = action switch
        {
            "create-development" => await caller.PostAsJsonAsync("/v1/developments", new { name = "Hillside", depositStrategy = "fixed" }, ct),
            "edit-development" => await caller.PutAsJsonAsync($"/v1/developments/{Riverside}", new { name = "Riverside Gardens II", depositStrategy = "fixed" }, ct),
            "reserve-self" => await caller.PostAsJsonAsync($"/v1/units/{Unit}/reservations", new { deposit = 1_000m, currency = "GBP" }, ct),
            "reserve-for-buyer" => await caller.PostAsJsonAsync($"/v1/units/{Unit}/reservations", new { buyerId = Owner, deposit = 1_000m, currency = "GBP" }, ct),
            "read" => await caller.GetAsync(reservation, ct),
            "cancel-held" or "cancel-confirmed" => await caller.DeleteAsync(reservation, ct),
            "read-deposit" => await caller.GetAsync($"{reservation}/deposit", ct),
            "view-board" => await caller.GetAsync($"/v2/developments/{Riverside}/board", ct),
            "my-progress" => await caller.GetAsync("/v2/me/progress", ct),
            "edit-unit" => await caller.PutAsJsonAsync($"/v2/units/{Unit}", new { price = 255_000m, description = "Updated by an admin." }, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };

        Assert.Equal(expected, (int)response.StatusCode);
    }
}
