using HomeBuild.Domain;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace HomeBuild.Api;

/// <summary>
/// plot_number is being renamed to plot_reference by expand and contract. While both columns exist, every insert or
/// update of a unit writes both, so the version before this one (which reads plot_number) and this one can run
/// against the same schema.
/// </summary>
internal static class PlotReference
{
    public const string OldColumnProperty = "PlotNumberColumn";

    public static void CopyToOldColumn(ChangeTracker changeTracker)
    {
        foreach (var entry in changeTracker.Entries<Unit>())
        {
            if (entry.State is EntityState.Added or EntityState.Modified)
            {
                entry.Property<int>(OldColumnProperty).CurrentValue = entry.Entity.PlotNumber;
            }
        }
    }
}