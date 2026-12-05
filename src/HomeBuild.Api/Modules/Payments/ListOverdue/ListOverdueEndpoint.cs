using HomeBuild.Payments;
using Microsoft.AspNetCore.Http.HttpResults;

namespace HomeBuild.Api.Modules.Payments.ListOverdue;

/// <summary>C7 Lab 6: overdue stage payments (admin), through the Payments core's use case.</summary>
internal static class ListOverdueEndpoint
{
    public static IEndpointRouteBuilder MapListOverdue(this IEndpointRouteBuilder app)
    {
        app.MapGet("/payments/overdue", List)
            .WithName("ListOverdueStagePayments")
            .WithSummary("Stage payments unpaid past their terms (admin)")
            .RequireAuthorization(Policies.CanManageCatalogue)
            .MapToApiVersion(2);
        return app;
    }

    static async Task<Ok<IReadOnlyList<OverdueResponse>>> List(IOverdueStagePayments overdue, TimeProvider clock, CancellationToken cancellationToken) =>
        TypedResults.Ok<IReadOnlyList<OverdueResponse>>([.. (await overdue.ListAsync(clock.GetUtcNow(), cancellationToken))
            .Select(o => new OverdueResponse(o.UnitId.Value, o.Milestone.ToString(), o.Amount.Amount, o.Amount.Currency, o.DueFrom, o.DaysOverdue))]);
}

internal sealed record OverdueResponse(Guid UnitId, string Milestone, decimal Amount, string Currency, DateTimeOffset DueFrom, int DaysOverdue);
