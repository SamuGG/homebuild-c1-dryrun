using System.Net;
using System.Net.Http.Json;

namespace HomeBuild.Web.Api;

public sealed record HandoverPack(Guid UnitId, Guid ReservationId, DateTimeOffset HandedOverAt, DateOnly DefectsPeriodEndsOn,
    IReadOnlyList<string> Checklist, IReadOnlyList<string> Warranties);

public sealed record SnagTimelineEntry(Guid Id, DateTimeOffset At, string Kind, string Actor, string? From, string? To, string? Text);

/// <summary>C10 Lab 3: a snag as the API shows the caller's party (the buyer's never has internal notes).</summary>
public sealed record SnagView(Guid Id, string Area, string Description, string Severity, string State, DateOnly? VisitOn,
    IReadOnlyList<SnagTimelineEntry> Timeline, IReadOnlyList<string> Actions, Guid? UnitId = null);

/// <summary>C10 Lab 3: handover and snags.</summary>
public interface IAftercareClient
{
    Task<HandoverPack?> GetHandoverAsync(Guid reservationId, CancellationToken cancellationToken);

    Task<ApiProblem?> CompleteHandoverAsync(Guid unitId, IReadOnlyList<string> done, IReadOnlyList<string> warranties, CancellationToken cancellationToken);

    Task<IReadOnlyList<SnagView>> GetMySnagsAsync(Guid reservationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SnagView>> GetSiteSnagsAsync(Guid developmentId, string state, CancellationToken cancellationToken);

    Task<ApiProblem?> ReportSnagAsync(Guid reservationId, string area, string description, string severity, CancellationToken cancellationToken);

    Task<ApiProblem?> ActAsync(Guid snagId, string action, DateOnly? visitOn, CancellationToken cancellationToken);

    Task<ApiProblem?> CommentAsync(Guid snagId, string text, bool internalNote, CancellationToken cancellationToken);
}

internal sealed class AftercareClient(HomeBuild.Web.Auth.UserApi api) : IAftercareClient
{
    public async Task<HandoverPack?> GetHandoverAsync(Guid reservationId, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        using var response = await http.GetAsync($"v2/reservations/{reservationId}/handover", cancellationToken);
        return response.StatusCode == HttpStatusCode.OK ? await response.Content.ReadFromJsonAsync<HandoverPack>(cancellationToken) : null;
    }

    public async Task<ApiProblem?> CompleteHandoverAsync(Guid unitId, IReadOnlyList<string> done, IReadOnlyList<string> warranties, CancellationToken cancellationToken) =>
        await SendAsync(http => http.PostAsJsonAsync($"v2/units/{unitId}/handover", new { done, warranties }, cancellationToken), cancellationToken);

    public async Task<IReadOnlyList<SnagView>> GetMySnagsAsync(Guid reservationId, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        using var response = await http.GetAsync($"v2/reservations/{reservationId}/snags", cancellationToken);
        return response.StatusCode == HttpStatusCode.OK ? await response.Content.ReadFromJsonAsync<List<SnagView>>(cancellationToken) ?? [] : [];
    }

    public async Task<IReadOnlyList<SnagView>> GetSiteSnagsAsync(Guid developmentId, string state, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        var query = state.Length == 0 ? "" : $"?state={Uri.EscapeDataString(state)}";
        return await http.GetFromJsonAsync<List<SnagView>>($"v2/developments/{developmentId}/snags{query}", cancellationToken) ?? [];
    }

    public async Task<ApiProblem?> ReportSnagAsync(Guid reservationId, string area, string description, string severity, CancellationToken cancellationToken) =>
        await SendAsync(http => http.PostAsJsonAsync($"v2/reservations/{reservationId}/snags", new { area, description, severity, report = true }, cancellationToken), cancellationToken);

    public async Task<ApiProblem?> ActAsync(Guid snagId, string action, DateOnly? visitOn, CancellationToken cancellationToken) =>
        await SendAsync(http => http.PostAsJsonAsync($"v2/snags/{snagId}/{action.ToLowerInvariant()}", new { visitOn }, cancellationToken), cancellationToken);

    public async Task<ApiProblem?> CommentAsync(Guid snagId, string text, bool internalNote, CancellationToken cancellationToken) =>
        await SendAsync(http => http.PostAsJsonAsync($"v2/snags/{snagId}/comments", new { text, @internal = internalNote }, cancellationToken), cancellationToken);

    private async Task<ApiProblem?> SendAsync(Func<HttpClient, Task<HttpResponseMessage>> send, CancellationToken cancellationToken)
    {
        using var http = api.CreateClient();
        using var response = await send(http);
        return response.IsSuccessStatusCode ? null : await ProblemReader.ReadAsync(response, cancellationToken);
    }
}
