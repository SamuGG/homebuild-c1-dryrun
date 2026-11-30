using HomeBuild.Web.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBuild.Web.Tests;

/// <summary>A catalogue that needs no API; the units call can be held open to test streaming.</summary>
public sealed class FakeCatalogue : ICatalogueClient
{
    public static readonly Guid Riverside = Guid.Parse("0199a4f0-0000-7000-8000-000000000001");
    public static readonly Guid Plot1 = Guid.Parse("0199a4f0-0000-7000-8001-000000000001");

    public TaskCompletionSource UnitsGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool HoldUnits { get; init; }

    public Task<IReadOnlyList<DevelopmentSummary>> ListDevelopmentsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DevelopmentSummary>>([new(Riverside, "Riverside Gardens")]);

    public Task<DevelopmentSummary?> GetDevelopmentAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(id == Riverside ? new DevelopmentSummary(Riverside, "Riverside Gardens") : null);

    public async Task<IReadOnlyList<UnitSummary>> ListUnitsAsync(Guid developmentId, CancellationToken cancellationToken)
    {
        if (HoldUnits)
        {
            await UnitsGate.Task.WaitAsync(cancellationToken);
        }

        return [new(Plot1, 1, 250_000m, "GBP", "Available")];
    }

    public Task<UnitDetail?> GetUnitAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(id == Plot1 ? new UnitDetail(Plot1, Riverside, 1, 250_000m, "GBP", "Available") : null);
}

/// <summary>The web app over a fake catalogue.</summary>
public sealed class WebFactory(FakeCatalogue catalogue) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(s => s.AddSingleton<ICatalogueClient>(catalogue));
}
