using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>C4 Lab 4: the brief's table, one row per role and action. Filled from the brief before the code.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class RoleActionTests(PostgresFixture postgres)
{
    private const string Riverside = "0199a4f0-0000-7000-8000-000000000001";
    private const string Unit = "0199a4f0-0000-7000-8001-000000000001";
    private const string Plot3 = "0199a4f0-0000-7000-8001-000000000003";
    private static readonly Guid Owner = Guid.Parse(TestTokens.BuyerA);

    // "buyer" is the owning buyer; "other-buyer" is a buyer who doesn't own the reservation.
    public static IEnumerable<(string Role, string Action, int Expected)> Table()
    {
        yield return ("admin", "create-development", 201);
        yield return ("sales-agent", "create-development", 403);
        yield return ("site-manager", "create-development", 403);
        yield return ("buyer", "create-development", 403);
        yield return ("admin", "edit-development", 204);
        yield return ("sales-agent", "edit-development", 403);
        yield return ("site-manager", "edit-development", 403);
        yield return ("buyer", "edit-development", 403);
        yield return ("buyer", "reserve-self", 201);
        yield return ("sales-agent", "reserve-for-buyer", 201);
        yield return ("buyer", "reserve-for-buyer", 400);
        yield return ("sales-agent", "reserve-self", 400);
        yield return ("admin", "reserve-for-buyer", 403);
        yield return ("site-manager", "reserve-for-buyer", 403);
        yield return ("buyer", "read", 200);
        yield return ("other-buyer", "read", 404);
        yield return ("sales-agent", "read", 200);
        yield return ("admin", "read", 200);
        yield return ("site-manager", "read", 403);
        yield return ("buyer", "cancel-held", 204);
        yield return ("other-buyer", "cancel-held", 404);
        yield return ("sales-agent", "cancel-held", 204);
        yield return ("admin", "cancel-held", 204);
        yield return ("site-manager", "cancel-held", 403);
        yield return ("buyer", "cancel-confirmed", 403);
        yield return ("sales-agent", "cancel-confirmed", 204);
        yield return ("admin", "cancel-confirmed", 204);
        yield return ("site-manager", "cancel-confirmed", 403);
        // C5 Lab 5: PUT /v2/units/{id}.
        yield return ("admin", "edit-unit", 204);
        yield return ("sales-agent", "edit-unit", 403);
        yield return ("site-manager", "edit-unit", 403);
        yield return ("buyer", "edit-unit", 403);
        // C5 Lab 6: the staff board and the buyer's progress.
        yield return ("admin", "view-board", 200);
        yield return ("site-manager", "view-board", 200);
        yield return ("sales-agent", "view-board", 403);
        yield return ("buyer", "view-board", 403);
        yield return ("buyer", "my-progress", 200);
        yield return ("admin", "my-progress", 403);
        yield return ("sales-agent", "my-progress", 403);
        yield return ("site-manager", "my-progress", 403);
        yield return ("buyer", "read-deposit", 200);
        yield return ("other-buyer", "read-deposit", 404);
        yield return ("admin", "read-deposit", 200);
        yield return ("sales-agent", "read-deposit", 403);
        yield return ("site-manager", "read-deposit", 403);
        // C7 Lab 4: site work. "site-manager" has no assignment; A runs Riverside (the unit's development), B runs Orchard Fields.
        foreach (var (action, ok) in new[] { ("start-milestone", 200), ("complete-milestone", 200), ("write-diary", 201), ("presign-diary-photo", 503) })
        {
            yield return ("site-manager-a", action, ok);
            yield return ("site-manager-b", action, 403);
            yield return ("site-manager", action, 403);
            yield return ("admin", action, 403);
            yield return ("sales-agent", action, 403);
            yield return ("buyer", action, 403);
        }

        yield return ("site-manager-a", "read-diary", 200);
        yield return ("admin", "read-diary", 200);
        yield return ("site-manager-b", "read-diary", 403);
        yield return ("site-manager", "read-diary", 403);
        yield return ("sales-agent", "read-diary", 403);
        yield return ("buyer", "read-diary", 403);
        yield return ("admin", "correct-milestone", 200);
        yield return ("site-manager-a", "correct-milestone", 403);
        yield return ("site-manager-b", "correct-milestone", 403);
        yield return ("site-manager", "correct-milestone", 403);
        yield return ("sales-agent", "correct-milestone", 403);
        yield return ("buyer", "correct-milestone", 403);
    }

    private static string TokenFor(string role) => role switch
    {
        "buyer" => TestTokens.Access("buyer", Owner.ToString()),
        "other-buyer" => TestTokens.Access("buyer", TestTokens.OtherBuyer),
        "site-manager-a" => TestTokens.Access("site-manager", TestTokens.SiteManagerA),
        "site-manager-b" => TestTokens.Access("site-manager", TestTokens.SiteManagerB),
        _ => TestTokens.Access(role),
    };

    [Test]
    [MethodDataSource(nameof(Table))]
    public async Task Role_by_action(string role, string action, int expected, CancellationToken cancellationToken)
    {
        await using var api = await postgres.NewApiAsync();
        var ct = cancellationToken;
        using var owner = api.CreateClient();
        owner.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TokenFor("buyer"));
        using var caller = api.CreateClient();
        caller.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TokenFor(role));

        // Reservation actions need the owning buyer's reservation first.
        Uri? reservation = null;
        if (action is "read" or "cancel-held" or "cancel-confirmed" or "read-deposit")
        {
            using var created = await owner.PostAsJsonAsync($"/v1/units/{Unit}/reservations", new { deposit = 1_000m, currency = "GBP" }, ct);
            await Assert.That(created.StatusCode).IsEqualTo(HttpStatusCode.Created);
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
            // C7 Lab 4: the seed has the unit's Foundations in progress and Frame not started; plot 3's Frame completed on 4 July.
            "start-milestone" => await caller.PostAsJsonAsync($"/v2/units/{Unit}/milestones/Frame/start", new { }, ct),
            "complete-milestone" => await caller.PostAsJsonAsync($"/v2/units/{Unit}/milestones/Foundations/complete", new { }, ct),
            "correct-milestone" => await caller.PostAsJsonAsync($"/v2/units/{Plot3}/milestones/Frame/correction",
                new { completedAt = new DateTimeOffset(2026, 7, 10, 9, 0, 0, TimeSpan.Zero), reason = "Entered late" }, ct),
            "write-diary" => await caller.PostAsJsonAsync($"/v2/units/{Unit}/diary", new { date = "2026-12-01", text = "Scaffold up.", weather = "Dry" }, ct),
            "read-diary" => await caller.GetAsync($"/v2/units/{Unit}/diary", ct),
            // Allowed callers get 503: the tests configure no photo bucket.
            "presign-diary-photo" => await caller.PostAsync($"/v2/units/{Unit}/diary/photos", null, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };

        await Assert.That((int)response.StatusCode).IsEqualTo(expected);
    }
}
