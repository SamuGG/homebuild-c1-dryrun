using System.Net.Http.Json;

namespace HomeBuild.Web.Api;

public sealed record BoardView(IReadOnlyList<string> Stages, IReadOnlyList<BoardUnit> Units);

public sealed record BoardUnit(Guid UnitId, int PlotNumber, string SalesStatus, int StageIndex, string Stage, string SiteNotes, string? SignedOffBy);

public sealed record BuyerHome(Guid ReservationId, int PlotNumber, string ReservationState, DateTimeOffset HoldExpiresAt, string Progress, int PercentComplete, IReadOnlyList<string> Documents);

/// <summary>C5 Lab 6: the staff board and the buyer's progress, from their separate API endpoints and DTOs.</summary>
public interface IProgressClient
{
    Task<BoardView?> GetBoardAsync(Guid developmentId, CancellationToken cancellationToken);

    Task<IReadOnlyList<BuyerHome>> GetMyProgressAsync(CancellationToken cancellationToken);
}

internal sealed class ProgressClient(HomeBuild.Web.Auth.UserApi api) : IProgressClient
{
    public async Task<BoardView?> GetBoardAsync(Guid developmentId, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        return await http.GetFromJsonAsync<BoardView>($"v2/developments/{developmentId}/board", cancellationToken);
    }

    public async Task<IReadOnlyList<BuyerHome>> GetMyProgressAsync(CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        return await http.GetFromJsonAsync<List<BuyerHome>>("v2/me/progress", cancellationToken) ?? [];
    }
}
