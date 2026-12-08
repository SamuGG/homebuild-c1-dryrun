using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Npgsql;

// C8 Lab 5: race scenarios against running API instances.
//   dotnet run --project tools/RaceScript -- <A|B|C|D> http://localhost:5081 http://localhost:5082
// Environment (from tools/RaceScript/start-instances.sh, never printed):
//   RACE_SIGNING_KEY      base64 HS256 key the instances trust (as CI's user-jwts key)
//   RACE_WEBHOOK_SECRET   the instances' Payments:WebhookSecret
//   HOMEBUILD_MIGRATIONS_CONNECTION   owner connection, for memberships and scenario setup
var scenario = args.ElementAtOrDefault(0)?.ToUpperInvariant() ?? "A";
var apis = args.Skip(1).Select(a => new Uri(a)).DefaultIfEmpty(new Uri("http://localhost:5081")).ToArray();
var race = new Race(apis,
    Convert.FromBase64String(Environment.GetEnvironmentVariable("RACE_SIGNING_KEY") ?? throw new InvalidOperationException("RACE_SIGNING_KEY is not set")),
    Environment.GetEnvironmentVariable("RACE_WEBHOOK_SECRET") ?? throw new InvalidOperationException("RACE_WEBHOOK_SECRET is not set"),
    Environment.GetEnvironmentVariable("HOMEBUILD_MIGRATIONS_CONNECTION") ?? throw new InvalidOperationException("HOMEBUILD_MIGRATIONS_CONNECTION is not set"));

return scenario switch
{
    "A" => await race.ScenarioA(buyers: 20),
    "B" => await race.ScenarioB(),
    "C" => await race.ScenarioC(),
    "D" => await race.ScenarioD(),
    _ => throw new ArgumentException($"Unknown scenario {scenario}"),
};

internal sealed class Race(Uri[] apis, byte[] signingKey, string webhookSecret, string ownerConnection)
{
    public const string Issuer = "race-script";
    public const string ClientId = "race-script";
    private static readonly Guid DemoTenant = Guid.Parse("0199a4f0-0000-7000-8003-000000000001");
    private readonly HttpClient[] clients = [.. apis.Select(a => new HttpClient { BaseAddress = a })];

    /// <summary>Scenario A: N buyers reserve one unit at once, spread over the instances. Expected: one Held, N-1 conflicts.</summary>
    public async Task<int> ScenarioA(int buyers)
    {
        var unit = await FreeUnitAsync();
        var subs = await NewBuyersAsync(buyers);
        Console.WriteLine($"Scenario A: {buyers} buyers reserve unit {unit} over {apis.Length} instance(s)");
        var clock = Stopwatch.StartNew();
        var results = await Task.WhenAll(subs.Select((sub, i) => ReserveAsync(clients[i % clients.Length], sub, unit)));
        foreach (var (sub, instance, status, state, _) in results.OrderBy(r => r.Status))
        {
            Console.WriteLine($"  buyer {sub.ToString()[^4..]} via :{instance} -> {(int)status} {state}");
        }

        var held = results.Count(r => r.State == "Held");
        var conflicts = results.Count(r => r.Status == HttpStatusCode.Conflict);
        Console.WriteLine($"Result: {held} Held, {conflicts} conflicts, {results.Length - held - conflicts} other ({clock.ElapsedMilliseconds} ms)");
        await ReleaseAsync(unit);
        return held == 1 && conflicts == buyers - 1 ? 0 : 1;
    }

    /// <summary>Scenario B: buyer 1 pays after the hold expired and buyer 2 holds the unit. Expected: refund, buyer 2 keeps it.</summary>
    public async Task<int> ScenarioB()
    {
        var unit = await FreeUnitAsync();
        var buyers = await NewBuyersAsync(2);
        var late = (await ReserveAsync(clients[0], buyers[0], unit)).Id;
        await ExpireAsync(late, unit);
        var other = (await ReserveAsync(clients[^1], buyers[1], unit)).Id;
        var session = $"cs_race_b_{Guid.CreateVersion7():N}";
        var code = await DeliverAsync(clients[0], $"evt_race_{Guid.CreateVersion7():N}", session, late);
        Console.WriteLine($"Scenario B: late payment for expired {Short(late)} while {Short(other)} holds unit {unit}");
        Console.WriteLine($"  webhook -> {(int)code}");
        Console.WriteLine($"  late reservation:  {await ScalarAsync($"SELECT split_part(state, '|', 1) FROM sales.reservations WHERE id = '{late}'")}");
        Console.WriteLine($"  other reservation: {await ScalarAsync($"SELECT split_part(state, '|', 1) FROM sales.reservations WHERE id = '{other}'")}");
        Console.WriteLine($"  deposit:           {await ScalarAsync($"SELECT status FROM payments.deposits WHERE session_id = '{session}'")}");
        Console.WriteLine($"  refund:            {await ScalarAsync($"SELECT coalesce((SELECT status FROM payments.refunds WHERE session_id = '{session}'), 'none') ")}");
        await ReleaseAsync(unit);
        return 0;
    }

    /// <summary>Scenario C: buyer pays after the hold expired and the unit is still free. Expected: re-held and confirmed.</summary>
    public async Task<int> ScenarioC()
    {
        var unit = await FreeUnitAsync();
        var buyer = (await NewBuyersAsync(1))[0];
        var late = (await ReserveAsync(clients[0], buyer, unit)).Id;
        await ExpireAsync(late, unit);
        var code = await DeliverAsync(clients[^1], $"evt_race_{Guid.CreateVersion7():N}", $"cs_race_c_{Guid.CreateVersion7():N}", late);
        Console.WriteLine($"Scenario C: late payment for expired {Short(late)}, unit {unit} still free");
        Console.WriteLine($"  webhook -> {(int)code}");
        Console.WriteLine($"  reservation: {await ScalarAsync($"SELECT split_part(state, '|', 1) FROM sales.reservations WHERE id = '{late}'")}");
        Console.WriteLine($"  unit:        {await ScalarAsync($"SELECT status FROM sales.units WHERE id = '{unit}'")}");
        await ReleaseAsync(unit);
        return 0;
    }

    /// <summary>
    /// Scenario D: two webhooks for one session at the same moment on two instances. Expected: one DepositPaid. Also the
    /// neighbouring race, two sessions paid for one reservation (two checkout tabs): one confirms, the other is refunded.
    /// </summary>
    public async Task<int> ScenarioD()
    {
        var failures = 0;
        foreach (var mode in new[] { "same event ID, a redelivery", "two event IDs", "two sessions" })
        {
            var unit = await FreeUnitAsync();
            var buyer = (await NewBuyersAsync(1))[0];
            var reservation = (await ReserveAsync(clients[0], buyer, unit)).Id;
            var session = $"cs_race_d_{Guid.CreateVersion7():N}";
            var first = $"evt_race_{Guid.CreateVersion7():N}";
            var clock = Stopwatch.StartNew();
            var codes = await Task.WhenAll(
                DeliverAsync(clients[0], first, session, reservation),
                DeliverAsync(clients[^1], mode.StartsWith("same", StringComparison.Ordinal) ? first : $"evt_race_{Guid.CreateVersion7():N}",
                    mode == "two sessions" ? $"cs_race_d_{Guid.CreateVersion7():N}" : session, reservation));
            var elapsed = clock.ElapsedMilliseconds;
            var deposits = await ScalarAsync($"SELECT count(*) FROM payments.deposits WHERE reservation_id = '{reservation}'");
            var refunds = await ScalarAsync($"SELECT count(*) FROM payments.refunds WHERE reservation_id = '{reservation}'");
            var state = await ScalarAsync($"SELECT split_part(state, '|', 1) FROM sales.reservations WHERE id = '{reservation}'");
            Console.WriteLine($"Scenario D ({mode}): :{apis[0].Port} -> {(int)codes[0]}, :{apis[^1].Port} -> {(int)codes[1]}; deposits {deposits}; refunds {refunds}; reservation {state} ({elapsed} ms)");
            var expected = mode == "two sessions" ? (deposits == "2" && refunds == "1") : (deposits == "1" && refunds == "0");
            failures += expected && state == "Confirmed" ? 0 : 1;
            await ReleaseAsync(unit);
        }

        return failures;
    }

    private static string Short(Guid id) => id.ToString()[^4..];

    private async Task<HttpStatusCode> DeliverAsync(HttpClient client, string eventId, string sessionId, Guid reservation)
    {
        var payload = new JsonObject
        {
            ["id"] = eventId,
            ["object"] = "event",
            ["api_version"] = "2026-10-28.endive",
            ["created"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["livemode"] = false,
            ["pending_webhooks"] = 1,
            ["type"] = "checkout.session.completed",
            ["data"] = new JsonObject
            {
                ["object"] = new JsonObject
                {
                    ["id"] = sessionId,
                    ["object"] = "checkout.session",
                    ["client_reference_id"] = reservation.ToString(),
                    ["metadata"] = new JsonObject { ["tenant_id"] = DemoTenant.ToString(), ["reservation_id"] = reservation.ToString() },
                    ["amount_total"] = 100_000,
                    ["currency"] = "gbp",
                    ["mode"] = "payment",
                    ["payment_status"] = "paid",
                    ["status"] = "complete",
                    ["payment_intent"] = $"pi_race_{Guid.CreateVersion7():N}",
                },
            },
        }.ToJsonString();
        using var request = new HttpRequestMessage(HttpMethod.Post, "webhooks/stripe") { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        request.Headers.Add("Stripe-Signature", SignWebhook(payload));
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    /// <summary>The hold passes, as C3's expiry (scheduled in C9) would record it: Expired, and the unit released.</summary>
    private Task ExpireAsync(Guid reservation, Guid unit) => ExecuteAsync($"""
        UPDATE sales.reservations SET state = 'Expired|' || to_char(now() AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"+00:00"') WHERE id = '{reservation}';
        UPDATE sales.units SET status = 'Available' WHERE id = '{unit}';
        """);

    /// <summary>Leaves the unit free for the next run: active reservations cancelled, the unit available.</summary>
    private Task ReleaseAsync(Guid unit) => ExecuteAsync($"""
        UPDATE sales.reservations SET state = 'Cancelled|' || to_char(now() AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"+00:00"')
          WHERE unit_id = '{unit}' AND status IN ('held', 'confirmed');
        UPDATE sales.units SET status = 'Available' WHERE id = '{unit}';
        """);

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ownerConnection);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<string> ScalarAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ownerConnection);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        try
        {
            return (await command.ExecuteScalarAsync())?.ToString() ?? "(none)";
        }
        catch (PostgresException e)
        {
            return $"({e.MessageText})";
        }
    }

    private async Task<(Guid Sub, int Instance, HttpStatusCode Status, string State, Guid Id)> ReserveAsync(HttpClient client, Guid sub, Guid unit)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"v2/units/{unit}/reservations") { Content = JsonContent.Create(new { deposit = 1_000m, currency = "GBP" }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(sub));
        request.Headers.Add("Idempotency-Key", Guid.CreateVersion7().ToString());
        using var response = await client.SendAsync(request);
        var body = response.StatusCode == HttpStatusCode.Created ? JsonElement.Parse(await response.Content.ReadAsStringAsync()) : default;
        var state = response.StatusCode == HttpStatusCode.Created ? body.GetProperty("state").GetString() ?? "?" : "conflict";
        var id = response.StatusCode == HttpStatusCode.Created ? body.GetProperty("id").GetGuid() : Guid.Empty;
        return (sub, client.BaseAddress!.Port, response.StatusCode, response.StatusCode == HttpStatusCode.Conflict ? "conflict" : state, id);
    }

    /// <summary>An HS256 token shaped like Cognito's access tokens (token_use, client_id, cognito:groups), one sub per buyer.</summary>
    private string Token(Guid sub)
    {
        static string B64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var header = B64(Encoding.UTF8.GetBytes("""{"alg":"HS256","typ":"JWT"}"""));
        var payload = B64(Encoding.UTF8.GetBytes(new JsonObject
        {
            ["iss"] = Issuer,
            ["sub"] = sub.ToString(),
            ["token_use"] = "access",
            ["client_id"] = ClientId,
            ["cognito:groups"] = new JsonArray("buyer"),
            ["iat"] = now,
            ["nbf"] = now,
            ["exp"] = now + 900,
        }.ToJsonString()));
        return $"{header}.{payload}.{B64(HMACSHA256.HashData(signingKey, Encoding.ASCII.GetBytes($"{header}.{payload}")))}";
    }

    /// <summary>Stripe's header: t={unix},v1={hex HMAC-SHA256(secret, "{t}.{payload}")}.</summary>
    public string SignWebhook(string payload)
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return $"t={t},v1={Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(webhookSecret), Encoding.UTF8.GetBytes($"{t}.{payload}")))}";
    }

    /// <summary>New buyers with demo-tenant memberships (C4 Lab 5), so the tenant check lets them in.</summary>
    private async Task<Guid[]> NewBuyersAsync(int count)
    {
        var subs = Enumerable.Range(0, count).Select(_ => Guid.CreateVersion7()).ToArray();
        await using var connection = new NpgsqlConnection(ownerConnection);
        await connection.OpenAsync();
        foreach (var sub in subs)
        {
            await using var insert = new NpgsqlCommand("INSERT INTO tenancy.tenant_memberships (sub, tenant_id, roles) VALUES (@sub, @tenant, '{buyer}')", connection);
            insert.Parameters.AddWithValue("sub", sub.ToString());
            insert.Parameters.AddWithValue("tenant", DemoTenant);
            await insert.ExecuteNonQueryAsync();
        }

        return subs;
    }

    /// <summary>A demo-tenant unit with no active reservation (C3's partial unique index decides what "active" means).</summary>
    private async Task<Guid> FreeUnitAsync()
    {
        await using var connection = new NpgsqlConnection(ownerConnection);
        await connection.OpenAsync();
        await using var query = new NpgsqlCommand("""
            SELECT u.id FROM sales.units u
            WHERE u.tenant_id = @tenant AND u.status = 'Available'
              AND NOT EXISTS (SELECT 1 FROM sales.reservations r WHERE r.unit_id = u.id AND r.status IN ('held', 'confirmed'))
            ORDER BY u.id LIMIT 1
            """, connection);
        query.Parameters.AddWithValue("tenant", DemoTenant);
        return (Guid)(await query.ExecuteScalarAsync() ?? throw new InvalidOperationException("No free unit in the demo tenant"));
    }
}