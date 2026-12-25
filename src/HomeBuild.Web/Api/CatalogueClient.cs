using System.Net;

namespace HomeBuild.Web.Api;

/// <summary>The public catalogue, read from the API's anonymous v1 endpoints.</summary>
public interface ICatalogueClient
{
    Task<IReadOnlyList<DevelopmentSummary>> ListDevelopmentsAsync(CancellationToken cancellationToken);

    Task<DevelopmentSummary?> GetDevelopmentAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<UnitSummary>> ListUnitsAsync(Guid developmentId, CancellationToken cancellationToken);

    /// <summary>Available homes by development; one with none is missing.</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountAvailableUnitsAsync(CancellationToken cancellationToken);

    Task<UnitDetail?> GetUnitAsync(Guid id, CancellationToken cancellationToken);
}

public sealed record DevelopmentSummary(Guid Id, string Name);

public sealed record UnitSummary(Guid Id, int PlotNumber, decimal Price, string Currency, string Status);

public sealed record UnitDetail(Guid Id, Guid DevelopmentId, int PlotNumber, decimal Price, string Currency, string Status);

/// <summary>Typed client; its base address and the builder's tenant come from configuration (Api:BaseUrl, Api:TenantId).</summary>
internal sealed class CatalogueClient(HttpClient http) : ICatalogueClient
{
    private sealed record Page<T>(List<T> Items, int Total);

    private sealed record AvailableUnits(Guid DevelopmentId, int Available);

    public async Task<IReadOnlyList<DevelopmentSummary>> ListDevelopmentsAsync(CancellationToken cancellationToken) =>
        (await http.GetFromJsonAsync<Page<DevelopmentSummary>>("v1/developments?size=100", cancellationToken))?.Items ?? [];

    public Task<DevelopmentSummary?> GetDevelopmentAsync(Guid id, CancellationToken cancellationToken) =>
        GetOrNullAsync<DevelopmentSummary>($"v1/developments/{id}", cancellationToken);

    public async Task<IReadOnlyList<UnitSummary>> ListUnitsAsync(Guid developmentId, CancellationToken cancellationToken) =>
        await http.GetFromJsonAsync<List<UnitSummary>>($"v1/developments/{developmentId}/units", cancellationToken) ?? [];

    public async Task<IReadOnlyDictionary<Guid, int>> CountAvailableUnitsAsync(CancellationToken cancellationToken) =>
        (await http.GetFromJsonAsync<List<AvailableUnits>>("v1/developments/available-units", cancellationToken) ?? []).ToDictionary(c => c.DevelopmentId, c => c.Available);

    public Task<UnitDetail?> GetUnitAsync(Guid id, CancellationToken cancellationToken) =>
        GetOrNullAsync<UnitDetail>($"v1/units/{id}", cancellationToken);

    private async Task<T?> GetOrNullAsync<T>(string uri, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(uri, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return default;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
    }
}