using System.Net.Http.Json;

namespace HomeBuild.Web.Api;

public sealed record BoardView(IReadOnlyList<string> Stages, IReadOnlyList<BoardUnit> Units);

public sealed record BoardUnit(Guid UnitId, int PlotNumber, string SalesStatus, int StageIndex, string Stage, string SiteNotes, string? SignedOffBy);

public sealed record BuyerHome(Guid ReservationId, int PlotNumber, string ReservationState, DateTimeOffset HoldExpiresAt, string Progress, int PercentComplete, IReadOnlyList<string> Documents,
    string? PaymentNotice = null);

/// <summary>C5 Lab 6: the staff board and the buyer's progress, from their separate API endpoints and DTOs.</summary>
public interface IProgressClient
{
    /// <param name="show">C7 Lab 3: "behind", "handover" or empty for every unit.</param>
    Task<BoardView?> GetBoardAsync(Guid developmentId, string show, CancellationToken cancellationToken);

    Task<IReadOnlyList<BuyerHome>> GetMyProgressAsync(CancellationToken cancellationToken);

    /// <summary>C9 Lab 6: the buyer's notifications, written to S3 by the notifications Lambda.</summary>
    Task<IReadOnlyList<BuyerNotification>> GetMyNotificationsAsync(CancellationToken cancellationToken);

    /// <summary>C10 Lab 1: the extras open now for one of the buyer's reservations.</summary>
    Task<IReadOnlyList<OpenExtra>> GetOpenExtrasAsync(Guid reservationId, CancellationToken cancellationToken);

    /// <summary>C10 Lab 1: every extra for a development and its window, for staff.</summary>
    Task<IReadOnlyList<ExtraWindow>> GetExtrasAsync(Guid developmentId, CancellationToken cancellationToken);
}

public sealed record OpenExtra(Guid Id, string Name, string Category, decimal Price, string Currency, string ClosesAt);

public sealed record ExtraWindow(Guid Id, string Name, string Category, decimal Price, string Currency, string UnlockMilestone, string CloseMilestone, string? ConflictGroup, int MaxQuantity);

public sealed record BuyerNotification(Guid UnitId, string Type, string Text, DateTimeOffset At);

internal sealed class ProgressClient(HomeBuild.Web.Auth.UserApi api) : IProgressClient
{
    public async Task<BoardView?> GetBoardAsync(Guid developmentId, string show, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        var query = show.Length == 0 ? "" : $"?show={Uri.EscapeDataString(show)}";
        return await http.GetFromJsonAsync<BoardView>($"v2/developments/{developmentId}/board{query}", cancellationToken);
    }

    public async Task<IReadOnlyList<BuyerHome>> GetMyProgressAsync(CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        return await http.GetFromJsonAsync<List<BuyerHome>>("v2/me/progress", cancellationToken) ?? [];
    }

    public async Task<IReadOnlyList<BuyerNotification>> GetMyNotificationsAsync(CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        return await http.GetFromJsonAsync<List<BuyerNotification>>("v2/me/notifications", cancellationToken) ?? [];
    }

    public async Task<IReadOnlyList<OpenExtra>> GetOpenExtrasAsync(Guid reservationId, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        return await http.GetFromJsonAsync<List<OpenExtra>>($"v2/reservations/{reservationId}/extras", cancellationToken) ?? [];
    }

    public async Task<IReadOnlyList<ExtraWindow>> GetExtrasAsync(Guid developmentId, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        return await http.GetFromJsonAsync<List<ExtraWindow>>($"v2/developments/{developmentId}/extras", cancellationToken) ?? [];
    }
}
