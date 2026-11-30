using HomeBuild.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Sales.GetBoard;

/// <summary>C5 Lab 6: the staff milestone board for one development (site managers and admins).</summary>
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

    static async Task<Ok<BoardResponse>> GetBoard(DevelopmentId developmentId, SalesDbContext db, MilestoneReadModel milestones, CancellationToken cancellationToken)
    {
        var units = await db.Units.AsNoTracking().Where(u => u.DevelopmentId == developmentId).OrderBy(u => u.PlotNumber).ToListAsync(cancellationToken);
        return TypedResults.Ok(new BoardResponse(MilestoneReadModel.Stages, [.. units.Select(u =>
        {
            var m = milestones.For(u.Id);
            return new BoardUnit(u.Id.Value, u.PlotNumber, u.Status.ToString(), m.StageIndex, m.Stage, m.SiteNotes, m.SignedOffBy);
        })]));
    }
}

internal sealed record BoardResponse(IReadOnlyList<string> Stages, IReadOnlyList<BoardUnit> Units);

/// <summary>The staff view: internal fields (site notes, sign-off) included.</summary>
internal sealed record BoardUnit(Guid UnitId, int PlotNumber, string SalesStatus, int StageIndex, string Stage, string SiteNotes, string? SignedOffBy);
