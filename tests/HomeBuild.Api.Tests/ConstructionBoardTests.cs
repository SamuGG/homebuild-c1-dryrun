using System.Net.Http.Json;

namespace HomeBuild.Api.Tests;

/// <summary>C7 Lab 1: C5's board, now read from Construction's seeded BuildProgress, with the same route and DTO.</summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class ConstructionBoardTests(PostgresFixture postgres)
{
    private sealed record Board(string[] Stages, BoardUnit[] Units);

    private sealed record BoardUnit(Guid UnitId, int PlotNumber, string SalesStatus, int StageIndex, string Stage, string SiteNotes, string? SignedOffBy);

    [Test]
    [AsStaff("site-manager")]
    public async Task Board_reads_build_progress_from_Construction(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();

        var board = await client.GetFromJsonAsync<Board>("/v2/developments/0199a4f0-0000-7000-8000-000000000001/board", cancellationToken);

        await Assert.That(board!.Stages).Count().IsEqualTo(8);
        await Assert.That(board.Stages[^1]).IsEqualTo("Practical completion");
        await Assert.That(board.Units.Select(u => (u.PlotNumber, u.StageIndex, u.Stage)))
            .IsEquivalentTo([(1, 0, "Foundations"), (2, 2, "Roof"), (3, 3, "First fix")]);
        await Assert.That(board.Units.Single(u => u.PlotNumber == 3).SiteNotes).IsEqualTo("Inspection passed for Roof");
        await Assert.That(board.Units.Single(u => u.PlotNumber == 1).SignedOffBy).IsNull();
    }

    [Test]
    [AsStaff("site-manager")]
    public async Task Board_filters_with_the_specifications(CancellationToken cancellationToken)
    {
        using var api = await postgres.NewApiAsync();
        using var client = api.CreateClient();
        const string board = "/v2/developments/0199a4f0-0000-7000-8000-000000000001/board";

        // Plots 1–3 have 0, 2 and 3 milestones done; the seed plans one a month from June 2026, so all are behind by now.
        var behind = await client.GetFromJsonAsync<Board>($"{board}?show=behind", cancellationToken);
        var handover = await client.GetFromJsonAsync<Board>($"{board}?show=handover", cancellationToken);
        using var unknown = await client.GetAsync($"{board}?show=late", cancellationToken);

        await Assert.That(behind!.Units.Select(u => u.PlotNumber)).IsEquivalentTo([1, 2, 3]);
        await Assert.That(handover!.Units).IsEmpty();
        await Assert.That(unknown.StatusCode).IsEqualTo(System.Net.HttpStatusCode.BadRequest);
    }
}
