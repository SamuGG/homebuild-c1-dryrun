using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HomeBuild.Api.Tenancy;

/// <summary>Layer 1 of tenant isolation: a <c>tenant_id</c> shadow column and a global query filter on it.</summary>
internal interface ITenantScopedContext
{
    /// <summary>False for contexts built without a tenant (design time, tests that set up data): no filter.</summary>
    bool FilterByTenant { get; }

    Guid CurrentTenantId { get; }
}

internal static class TenantModel
{
    public const string Property = "TenantId";

    public static void HasTenant<T, TContext>(this EntityTypeBuilder<T> entity, TContext context)
        where T : class
        where TContext : DbContext, ITenantScopedContext
    {
        entity.Property<Guid>(Property);
        entity.HasIndex(Property);
        // e => !context.FilterByTenant || EF.Property<Guid>(e, "TenantId") == context.CurrentTenantId, with the context as a
        // constant of its own type: EF recognises that and reads the members from the context running each query.
        var e = Expression.Parameter(typeof(T), "e");
        var ctx = Expression.Constant(context, typeof(TContext));
        var tenantColumn = Expression.Call(typeof(EF), nameof(EF.Property), [typeof(Guid)], e, Expression.Constant(Property));
        var body = Expression.OrElse(
            Expression.Not(Expression.Property(ctx, nameof(ITenantScopedContext.FilterByTenant))),
            Expression.Equal(tenantColumn, Expression.Property(ctx, nameof(ITenantScopedContext.CurrentTenantId))));
        entity.HasQueryFilter(Expression.Lambda<Func<T, bool>>(body, e));
    }

    /// <summary>Stamps new rows with the context's tenant; rows of another tenant can't be added through a tenant's context.</summary>
    public static void StampTenant(this DbContext db, ITenantScopedContext context)
    {
        if (!context.FilterByTenant)
        {
            return;
        }

        foreach (var entry in db.ChangeTracker.Entries())
        {
            if (entry.State == EntityState.Added && entry.Metadata.FindProperty(Property) is not null)
            {
                entry.Property(Property).CurrentValue = context.CurrentTenantId;
            }
        }
    }
}
