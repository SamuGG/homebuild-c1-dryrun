using HomeBuild.Api.Modules.Sales;
using HomeBuild.Domain;
using HomeBuild.Domain.Construction;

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

    /// <param name="show">C7 Lab 3: <c>behind</c> (behind schedule) or <c>handover</c> (ready for handover); empty for every unit.</param>
    static async Task<Results<Ok<BoardResponse>, ValidationProblem>> GetBoard(DevelopmentId developmentId, ConstructionDbContext db, IUnitAvailability sales,
        TimeProvider clock, CancellationToken cancellationToken, string? show = null)
    {
        Specification<BuildProgress>? filter = show switch
        {
            null or "" => null,
            "behind" => BuildProgressSpecifications.BehindSchedule(DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime)),
            "handover" => BuildProgressSpecifications.ReadyForHandover(),
            _ => null,
        };
        if (filter is null && !string.IsNullOrEmpty(show))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["show"] = ["Use 'behind' or 'handover'."] });
        }

        var units = await sales.InDevelopmentAsync(developmentId, cancellationToken);
        var query = db.BuildProgress.AsNoTracking().Where(b => b.DevelopmentId == developmentId);
        // The specification goes into Where, so EF Core translates it to SQL.
        var progress = await (filter is null ? query : query.Where(filter.Expression)).ToDictionaryAsync(b => b.UnitId, cancellationToken);
        if (filter is not null)
        {
            units = [.. units.Where(u => progress.ContainsKey(u.UnitId))];
        }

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