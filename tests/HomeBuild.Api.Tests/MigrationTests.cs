using HomeBuild.Api.Modules.Catalogue;
using HomeBuild.Api.Modules.Sales;
using Microsoft.EntityFrameworkCore;

namespace HomeBuild.Api.Tests;

/// <summary>C3 Lab 2: a model change with no migration fails the build.</summary>
public sealed class MigrationTests
{
    [Test]
    public async Task Model_has_no_pending_changes()
    {
        // No database needed: HasPendingModelChanges compares the model with the last migration's snapshot.
        using var catalogue = new CatalogueDbContextFactory().CreateDbContext([]);
        using var sales = new SalesDbContextFactory().CreateDbContext([]);

        await Assert.That(catalogue.Database.HasPendingModelChanges()).IsFalse().Because("CatalogueDbContext has model changes with no migration.");
        await Assert.That(sales.Database.HasPendingModelChanges()).IsFalse().Because("SalesDbContext has model changes with no migration.");
    }
}
