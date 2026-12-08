using System.Security.Claims;

using HomeBuild.Domain;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;

namespace HomeBuild.Api.Modules.Sales;

/// <summary>C4 Lab 4: what may be done to one reservation, and by whom (the brief's table).</summary>
internal static class ReservationOperations
{
    public static readonly OperationAuthorizationRequirement Read = new() { Name = nameof(Read) };
    public static readonly OperationAuthorizationRequirement Cancel = new() { Name = nameof(Cancel) };
    public static readonly OperationAuthorizationRequirement ReadDeposit = new() { Name = nameof(ReadDeposit) };

    /// <summary>The caller's buyer identity: Cognito's <c>sub</c>, which is a GUID.</summary>
    public static BuyerId? BuyerOf(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue("sub"), out var sub) ? new BuyerId(sub) : null;
}

/// <summary>Resource-based authorisation: the owning buyer, or the staff roles the table allows for the operation.</summary>
internal sealed class ReservationAccessHandler
    : AuthorizationHandler<OperationAuthorizationRequirement, Reservation>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context,
        OperationAuthorizationRequirement requirement, Reservation reservation)
    {
        var user = context.User;
        var owns = user.IsInRole(Roles.Buyer) && ReservationOperations.BuyerOf(user) == reservation.BuyerId;
        var allowed = requirement.Name switch
        {
            nameof(ReservationOperations.Read) => owns || user.IsInRole(Roles.SalesAgent) || user.IsInRole(Roles.Admin),
            // Buyers may cancel only before the deposit is paid (Held); the endpoint enforces the state.
            nameof(ReservationOperations.Cancel) => owns || user.IsInRole(Roles.SalesAgent) || user.IsInRole(Roles.Admin),
            nameof(ReservationOperations.ReadDeposit) => owns || user.IsInRole(Roles.Admin),
            _ => false,
        };
        if (allowed)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}