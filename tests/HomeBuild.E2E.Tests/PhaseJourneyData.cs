using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

using Npgsql;

namespace HomeBuild.E2E.Tests;

/// <summary>
/// C10 Lab 6: what the extras and aftercare journeys need, set up by the journeys themselves on their own units (Riverside
/// plots 2 and 1): the site manager's assignment, a fresh build state, no basket, handover or snags from an earlier run, and the
/// signed Stripe webhooks the journeys deliver instead of paying on Stripe's page.
/// </summary>
internal static class PhaseJourneyData
{
    public static readonly Guid Tenant = Guid.Parse("0199a4f0-0000-7000-8003-000000000001");
    public static readonly Guid Development = Guid.Parse("0199a4f0-0000-7000-8000-000000000001"); // Riverside Gardens

    public static string ApiUrl => Environment.GetEnvironmentVariable("HOMEBUILD_E2E_API_URL") ?? "http://localhost:5080";

    /// <summary>The API that trusts the local test issuer, for the site manager's API calls (C10 Lab 1: one kind of token per API process).</summary>
    public static string StaffApiUrl => Environment.GetEnvironmentVariable("HOMEBUILD_E2E_STAFF_API_URL") ?? "http://localhost:5081";

    private static string Required(string name) =>
        Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException($"Set {name}.");

    private static readonly string[] Milestones = ["Foundations", "Frame", "Roof", "FirstFix", "Plastering", "SecondFix", "UtilitiesConnected", "PracticalCompletion"];

    public static readonly Guid ExtrasUnit = Guid.Parse("0199a4f0-0000-7000-8001-000000000002"); // Riverside plot 2
    // Not plot 3: Buyer_reserves_a_unit_and_sees_it_in_My_Home resets and reserves JourneyData.JourneyUnit in parallel, and
    // the loser of that race never reaches My Home (C12: the "one random journey" timeout). The catalogue journey only reads
    // plot 1's heading and price, which a reservation or handover doesn't change.
    public static readonly Guid SnagUnit = Guid.Parse("0199a4f0-0000-7000-8001-000000000001"); // Riverside plot 1

    /// <summary>A unit as a fresh journey: no reservation, Foundations done and Frame in progress, no extras, basket, order, handover or snags.
    /// Each journey has its own unit, so they can run side by side.</summary>
    public static async Task ResetAsync(Guid unit)
    {
        var progress = new JsonArray(Milestones.Select((m, i) => (JsonNode)new JsonObject
        {
            ["Status"] = i == 0 ? "Completed" : i == 1 ? "InProgress" : "NotStarted",
            ["Milestone"] = m,
            ["PlannedOn"] = new DateOnly(2026, 6 + Math.Min(i, 6), 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["CompletedAt"] = i == 0 ? "2026-06-04T00:00:00+00:00" : null,
            ["CompletedBy"] = i == 0 ? "site-manager" : null,
        }).ToArray());
        await SqlAsync($"""
            UPDATE sales.reservations SET state = 'Cancelled|' || to_char(now() AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS"+00:00"')
              WHERE unit_id = @unit AND status IN ('held', 'confirmed');
            UPDATE sales.units SET status = 'Available' WHERE id = @unit;
            INSERT INTO construction.site_assignments (site_manager, development_id, tenant_id) VALUES (@sm, @dev, @tenant) ON CONFLICT DO NOTHING;
            UPDATE construction.build_progress SET milestones = @progress::jsonb WHERE unit_id = @unit;
            DELETE FROM extras.unit_progress WHERE unit_id = @unit;
            DELETE FROM extras.orders WHERE unit_id = @unit; -- (lines cascade) an earlier run's paid order: a home buys each extra up to its limit
            DELETE FROM extras.baskets WHERE unit_id = @unit;
            DELETE FROM aftercare.snags WHERE unit_id = @unit;
            DELETE FROM aftercare.handovers WHERE unit_id = @unit;
            """, ("sm", Required("HOMEBUILD_E2E_SITE_MANAGER_SUB")), ("dev", Development), ("tenant", Tenant), ("progress", progress.ToJsonString()), ("unit", unit));
    }

    public static async Task<string?> ScalarAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return (await command.ExecuteScalarAsync())?.ToString();
    }

    private static async Task SqlAsync(string sql, params (string Name, object Value)[] parameters) => await ScalarAsync(sql, parameters);

    /// <summary>As the owner, with the tenant set: FORCE ROW LEVEL SECURITY applies to the owner too.</summary>
    private static async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(Required("HOMEBUILD_E2E_OWNER_CONNECTION"));
        await connection.OpenAsync();
        await using var tenant = new NpgsqlCommand($"SELECT set_config('app.tenant_id', '{Tenant}', false)", connection);
        await tenant.ExecuteScalarAsync();
        return connection;
    }

    /// <summary>The site manager completes a milestone through the API.</summary>
    public static async Task CompleteMilestoneAsync(Guid unit, string milestone)
    {
        using var http = new HttpClient { BaseAddress = new Uri(StaffApiUrl) };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Required("HOMEBUILD_E2E_STAFF_TOKEN"));
        using var response = await http.PostAsync($"/v2/units/{unit}/milestones/{milestone}/complete",
            new StringContent("{}", Encoding.UTF8, "application/json"));
        response.EnsureSuccessStatusCode();
    }

    /// <summary>What Stripe would send once the Checkout Session is paid, signed with the endpoint's secret.</summary>
    public static async Task DeliverPaidWebhookAsync(string sessionId, long amountMinor, IDictionary<string, string> metadata, string? reservationId = null)
    {
        var meta = new JsonObject();
        foreach (var (key, value) in metadata)
        {
            meta[key] = value;
        }

        var payload = new JsonObject
        {
            ["id"] = $"evt_e2e_{Guid.NewGuid():N}",
            ["object"] = "event",
            ["api_version"] = Stripe.StripeConfiguration.ApiVersion,
            ["created"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["livemode"] = false,
            ["pending_webhooks"] = 1,
            ["request"] = new JsonObject { ["id"] = null, ["idempotency_key"] = null },
            ["type"] = "checkout.session.completed",
            ["data"] = new JsonObject
            {
                ["object"] = new JsonObject
                {
                    ["id"] = sessionId,
                    ["object"] = "checkout.session",
                    ["client_reference_id"] = reservationId,
                    ["metadata"] = meta,
                    ["amount_total"] = amountMinor,
                    ["currency"] = "gbp",
                    ["mode"] = "payment",
                    ["payment_status"] = "paid",
                    ["status"] = "complete",
                    ["payment_intent"] = $"pi_e2e_{Guid.NewGuid():N}",
                },
            },
        }.ToJsonString();
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(Required("HOMEBUILD_E2E_WEBHOOK_SECRET")), Encoding.UTF8.GetBytes($"{t}.{payload}"));
        using var http = new HttpClient { BaseAddress = new Uri(ApiUrl) };
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/stripe") { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        request.Headers.Add("Stripe-Signature", $"t={t},v1={Convert.ToHexStringLower(mac)}");
        using var response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>The aftercare rules' clock (Debug builds only, /dev/clock).</summary>
    public static async Task AdvanceRulesClockAsync(int days)
    {
        using var http = new HttpClient { BaseAddress = new Uri(ApiUrl) };
        using var response = await http.PostAsync(days == 0 ? "/dev/clock/reset" : $"/dev/clock/advance?days={days}", null);
        response.EnsureSuccessStatusCode();
    }
}