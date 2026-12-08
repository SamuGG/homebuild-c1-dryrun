using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Api.Modules.Sales;
using HomeBuild.Api.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Tests;

/// <summary>C3 Lab 7, layer 1: the filter reads the tenant when the query runs, never a value copied when the context is created.</summary>
public class TenantFilterTests
{
    [Test]
    public async Task Context_created_before_the_tenant_is_known_filters_by_it_later()
    {
        var tenant = new TenantContext();
        await using var catalogue = new CatalogueDbContext(new DbContextOptionsBuilder<CatalogueDbContext>().UseNpgsql("Host=unused").Options, tenant);
        await using var sales = new SalesDbContext(new DbContextOptionsBuilder<SalesDbContext>().UseNpgsql("Host=unused").Options, tenant);

        tenant.TenantId = Guid.CreateVersion7();

        await Assert.That(catalogue.FilterByTenant).IsTrue();
        await Assert.That(sales.FilterByTenant).IsTrue();
        await Assert.That(catalogue.CurrentTenantId).IsEqualTo(tenant.TenantId.Value);
    }
}
