using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace HomeBuild.Web.Api;

/// <summary>An API ProblemDetails, with any field errors (400) keyed by the API's member names.</summary>
public sealed record ApiProblem(int Status, string? Type, string? Title, string? Detail, IReadOnlyDictionary<string, string[]> Errors);

/// <summary>A reservation the API created, or the problem it reported.</summary>
public sealed record ReservationResult(Guid? ReservationId, ApiProblem? Problem);

/// <summary>C5 Lab 5: Sales calls on behalf of the signed-in user (the "api" client attaches their access token).</summary>
public interface IReservationsClient
{
    Task<ReservationResult> ReserveAsync(Guid unitId, decimal deposit, string currency, CancellationToken cancellationToken);

    /// <summary>C8 Lab 1: a Stripe Checkout URL for the reservation's deposit, or the problem.</summary>
    Task<(Uri? CheckoutUrl, ApiProblem? Problem)> StartDepositPaymentAsync(Guid reservationId, CancellationToken cancellationToken);

    /// <summary>C8 Lab 1: the reservation's state (Held, Confirmed, ...), or null when the caller can't see it.</summary>
    Task<string?> GetStateAsync(Guid reservationId, CancellationToken cancellationToken);
}

internal sealed class ReservationsClient(HomeBuild.Web.Auth.UserApi api) : IReservationsClient
{
    public async Task<ReservationResult> ReserveAsync(Guid unitId, decimal deposit, string currency, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        using var response = await http.PostAsJsonAsync($"v1/units/{unitId}/reservations", new { deposit, currency }, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Created)
        {
            using var created = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return new(created.RootElement.GetProperty("id").GetGuid(), null);
        }

        return new(null, await ProblemReader.ReadAsync(response, cancellationToken));
    }

    public async Task<(Uri? CheckoutUrl, ApiProblem? Problem)> StartDepositPaymentAsync(Guid reservationId, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        using var response = await http.PostAsync($"v2/reservations/{reservationId}/deposit-session", null, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Created)
        {
            using var created = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return (new Uri(created.RootElement.GetProperty("url").GetString()!), null);
        }

        return (null, await ProblemReader.ReadAsync(response, cancellationToken));
    }

    public async Task<string?> GetStateAsync(Guid reservationId, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        using var response = await http.GetAsync($"v2/reservations/{reservationId}", cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        return body.RootElement.GetProperty("state").GetString();
    }
}

internal static class ProblemReader
{
    public static async Task<ApiProblem> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var status = (int)response.StatusCode;
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(body))
        {
            return new(status, null, response.ReasonPhrase, null, new Dictionary<string, string[]>());
        }

        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in e.EnumerateObject())
            {
                errors[p.Name] = [.. p.Value.EnumerateArray().Select(v => v.GetString() ?? "")];
            }
        }

        return new(status, Str(root, "type"), Str(root, "title"), Str(root, "detail"), errors);
    }

    private static string? Str(JsonElement root, string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
