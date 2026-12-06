using System.Net;
using System.Net.Http.Json;

namespace HomeBuild.Web.Api;

public sealed record BasketLine(Guid ExtraId, string Name, int Quantity, decimal UnitPrice);

/// <summary>C10 Lab 2: the buyer's basket as the API last recorded it. State is never ahead of the API's.</summary>
public sealed record BasketView(Guid? Id, string State, string Currency, IReadOnlyList<BasketLine> Items, decimal Total, string? Notice, DateTimeOffset? PaidAt);

/// <summary>C10 Lab 2: a basket of extras per reserved home, and paying for it on Stripe's Checkout page.</summary>
public interface IExtrasClient
{
    Task<BasketView?> GetBasketAsync(Guid reservationId, CancellationToken cancellationToken);

    Task<ApiProblem?> AddAsync(Guid reservationId, Guid extraId, CancellationToken cancellationToken);

    Task<ApiProblem?> RemoveAsync(Guid reservationId, Guid extraId, CancellationToken cancellationToken);

    Task<(Uri? Url, ApiProblem? Problem)> CheckoutAsync(Guid reservationId, CancellationToken cancellationToken);
}

internal sealed class ExtrasClient(HomeBuild.Web.Auth.UserApi api) : IExtrasClient
{
    public async Task<BasketView?> GetBasketAsync(Guid reservationId, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        using var response = await http.GetAsync($"v2/reservations/{reservationId}/basket", cancellationToken);
        return response.StatusCode == HttpStatusCode.OK ? await response.Content.ReadFromJsonAsync<BasketView>(cancellationToken) : null;
    }

    public async Task<ApiProblem?> AddAsync(Guid reservationId, Guid extraId, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        using var response = await http.PostAsJsonAsync($"v2/reservations/{reservationId}/basket/items", new { extraId }, cancellationToken);
        return response.IsSuccessStatusCode ? null : await ProblemReader.ReadAsync(response, cancellationToken);
    }

    public async Task<ApiProblem?> RemoveAsync(Guid reservationId, Guid extraId, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        using var response = await http.DeleteAsync($"v2/reservations/{reservationId}/basket/items/{extraId}", cancellationToken);
        return response.IsSuccessStatusCode ? null : await ProblemReader.ReadAsync(response, cancellationToken);
    }

    public async Task<(Uri? Url, ApiProblem? Problem)> CheckoutAsync(Guid reservationId, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        using var response = await http.PostAsync($"v2/reservations/{reservationId}/basket/checkout", null, cancellationToken);
        if (response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadFromJsonAsync<CheckoutUrl>(cancellationToken);
            return (body?.Url, null);
        }

        return (null, await ProblemReader.ReadAsync(response, cancellationToken));
    }

    private sealed record CheckoutUrl(Uri Url);
}
