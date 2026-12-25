using Bunit;

using HomeBuild.Web.Api;
using HomeBuild.Web.Components.Ui;

using Microsoft.Extensions.DependencyInjection;

namespace HomeBuild.Web.Components.Tests;

/// <summary>Data that depends on a parameter must reload when the parameter changes.</summary>
public sealed class LifecycleTests
{
    private sealed class TwoUnits : ICatalogueClient
    {
        public static readonly Guid One = Guid.NewGuid();
        public static readonly Guid Two = Guid.NewGuid();

        public Task<UnitDetail?> GetUnitAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<UnitDetail?>(new(id, Guid.Empty, id == One ? 1 : 2, 250_000m, "GBP", "Available"));

        public Task<IReadOnlyList<DevelopmentSummary>> ListDevelopmentsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<DevelopmentSummary?> GetDevelopmentAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<UnitSummary>> ListUnitsAsync(Guid developmentId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, int>> CountAvailableUnitsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [Test]
    public async Task Changing_UnitId_on_the_same_instance_shows_the_new_unit()
    {
        await using var ctx = new BunitContext();
        ctx.Services.AddSingleton<ICatalogueClient, TwoUnits>();
        var cut = ctx.Render<UnitSummaryCard>(p => p.Add(c => c.UnitId, TwoUnits.One));
        cut.WaitForState(() => cut.Find("h2").TextContent == "Plot 1");
        await Assert.That(cut.Find("h2").TextContent).IsEqualTo("Plot 1");

        cut.Render(p => p.Add(c => c.UnitId, TwoUnits.Two));

        cut.WaitForState(() => cut.Find("h2").TextContent == "Plot 2");
        await Assert.That(cut.Find("h2").TextContent).IsEqualTo("Plot 2");
    }
}