using System.Net.Http.Json;

using Microsoft.AspNetCore.Mvc.Testing;

namespace HomeBuild.Api.Tests;

[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class DevelopmentsEndpointTests(PostgresFixture postgres)
{
    [Test]
    public async Task Developments_endpoint_returns_two_developments(CancellationToken cancellationToken)
    {
        using var factory = await postgres.NewApiAsync();
        using var client = factory.CreateClient();

        var page = await client.GetFromJsonAsync<DevelopmentPage>("/v1/developments", cancellationToken);

        await Assert.That(page).IsNotNull();
        await Assert.That(page.Items.Length).IsEqualTo(2);
        await Assert.That(page.Items[0].Name).IsEqualTo("Riverside Gardens");
    }

    private sealed record Development(Guid Id, string Name);

    // C2 Lab 2: /developments returns a page.
    private sealed record DevelopmentPage(Development[] Items, int Page, int Size, int Total);
}