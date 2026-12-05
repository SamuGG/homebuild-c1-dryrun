using HomeBuild.Api.Modules.Sales;
using HomeBuild.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Construction.GetBoard;

/// <summary>
/// The staff milestone board for one development (site managers and admins). C5 Lab 6 built it on a read model in Sales;
/// C7 Lab 1 reads it from Construction's BuildProgress, with the same route and DTO.
/// </summary>
internal static class GetBoardEndpoint
{
    public static IEndpointRouteBuilder MapGetBoard(this IEndpointRouteBuilder app)
    {
        app.MapGet("/developments/{developmentId}/board", GetBoard)
            .WithName("GetBoardV2")
            .WithSummary("The milestone board: units by stage, with site notes (staff only)")
            .RequireAuthorization(Policies.CanViewBoard)
            .MapToApiVersion(2);
        return app;
    }

    static async Task<Ok<BoardResponse>> GetBoard(DevelopmentId developmentId, ConstructionDbContext db, IUnitAvailability sales, CancellationToken cancellationToken)
    {
        var units = await sales.InDevelopmentAsync(developmentId, cancellationToken);
        var progress = await db.BuildProgress.AsNoTracking().Where(b => b.DevelopmentId == developmentId).ToDictionaryAsync(b => b.UnitId, cancellationToken);
        return TypedResults.Ok(new BoardResponse(BuildStage.Names, [.. units.Select(u =>
        {
            var stage = progress.TryGetValue(u.UnitId, out var p) ? BuildStage.Of(p) : new BuildStage(0, BuildStage.Names.Length, BuildStage.Names[0], null);
            var notes = stage.LastCompleted is { } last ? $"Inspection passed for {BuildStage.Names[(int)last.Milestone]}" : "Awaiting soil survey sign-off";
            return new BoardUnit(u.UnitId.Value, u.PlotNumber, u.Status.ToString(), stage.Index, stage.Name, notes, stage.LastCompleted?.CompletedBy);
        })]));
    }
}

internal sealed record BoardResponse(IReadOnlyList<string> Stages, IReadOnlyList<BoardUnit> Units);

/// <summary>The staff view: internal fields (site notes, sign-off) included.</summary>
internal sealed record BoardUnit(Guid UnitId, int PlotNumber, string SalesStatus, int StageIndex, string Stage, string SiteNotes, string? SignedOffBy);
