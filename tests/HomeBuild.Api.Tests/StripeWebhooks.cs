using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

using Stripe;

namespace HomeBuild.Api.Tests;

/// <summary>
/// Builds Stripe-shaped events and signs them like Stripe does (EventUtility has no signing helper): the header is
/// <c>t={unix},v1={hex HMAC-SHA256(secret, "{t}.{payload}")}</c>.
/// </summary>
public static class StripeWebhooks
{
    /// <summary>Generated on each run, so that no secret is committed.</summary>
    public static readonly string Secret = $"whsec_{RandomNumberGenerator.GetHexString(32, lowercase: true)}";

    public static string SessionEvent(string eventId, string type, string sessionId, Guid? reservationId, Guid? tenantId, long amountMinor = 100_000)
    {
        var paid = type == "checkout.session.completed";
        var metadata = new JsonObject();
        if (tenantId is { } t)
        {
            metadata["tenant_id"] = t.ToString();
            metadata["reservation_id"] = reservationId?.ToString();
        }

        return new JsonObject
        {
            ["id"] = eventId,
            ["object"] = "event",
            ["api_version"] = StripeConfiguration.ApiVersion,
            ["created"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            ["livemode"] = false,
            ["pending_webhooks"] = 1,
            ["request"] = new JsonObject { ["id"] = null, ["idempotency_key"] = null },
            ["type"] = type,
            ["data"] = new JsonObject
            {
                ["object"] = new JsonObject
                {
                    ["id"] = sessionId,
                    ["object"] = "checkout.session",
                    ["client_reference_id"] = reservationId?.ToString(),
                    ["metadata"] = metadata,
                    ["amount_total"] = amountMinor,
                    ["currency"] = "gbp",
                    ["mode"] = "payment",
                    ["payment_status"] = paid ? "paid" : "unpaid",
                    ["status"] = paid ? "complete" : "expired",
                    ["payment_intent"] = paid ? $"pi_{sessionId}" : null,
                },
            },
        }.ToJsonString();
    }

    public static string Sign(string payload, string? secret = null, DateTimeOffset? at = null)
    {
        var t = (at ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret ?? Secret), Encoding.UTF8.GetBytes($"{t}.{payload}"));
        return $"t={t},v1={Convert.ToHexStringLower(mac)}";
    }

    public static HttpRequestMessage Request(string payload, string? signature)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/stripe") { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        if (signature is not null)
        {
            request.Headers.Add("Stripe-Signature", signature);
        }

        return request;
    }
}