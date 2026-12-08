using System.Security.Claims;

using HomeBuild.Domain;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Modules.Construction;

/// <summary>C7 Lab 4: what may be done on a development's site, and by whom.</summary>
internal static class SiteOperations
{
    public static readonly OperationAuthorizationRequirement ChangeMilestone = new() { Name = nameof(ChangeMilestone) };
    public static readonly OperationAuthorizationRequirement WriteDiary = new() { Name = nameof(WriteDiary) };
    public static readonly OperationAuthorizationRequirement ReadDiary = new() { Name = nameof(ReadDiary) };
}

/// <summary>The resource: the development the unit belongs to, as stored, never as sent in a request.</summary>
internal sealed record Site(DevelopmentId DevelopmentId);

/// <summary>
/// Resource-based authorisation (as C4 Lab 4 did for reservations): a site manager acts only on developments they're
/// assigned to (<c>construction.site_assignments</c>); admins may read diaries but not do site work.
/// </summary>
internal sealed class SiteAccessHandler(ConstructionDbContext db) : AuthorizationHandler<OperationAuthorizationRequirement, Site>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, OperationAuthorizationRequirement requirement, Site site)
    {
        var user = context.User;
        var sub = user.FindFirstValue("sub");
        var assigned = user.IsInRole(Roles.SiteManager) && sub is not null
            && await db.SiteAssignments.AnyAsync(a => a.SiteManager == sub && a.DevelopmentId == site.DevelopmentId);
        var allowed = requirement.Name switch
        {
            nameof(SiteOperations.ChangeMilestone) or nameof(SiteOperations.WriteDiary) => assigned,
            nameof(SiteOperations.ReadDiary) => assigned || user.IsInRole(Roles.Admin),
            _ => false,
        };
        if (allowed)
        {
            context.Succeed(requirement);
        }
    }
}