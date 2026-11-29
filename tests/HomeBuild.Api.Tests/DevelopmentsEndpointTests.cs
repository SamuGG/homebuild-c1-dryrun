using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HomeBuild.Api.Tests;

public sealed class DevelopmentsEndpointTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Developments_endpoint_returns_two_developments()
    {
        using var client = factory.CreateClient();

        var page = await client.GetFromJsonAsync<DevelopmentPage>(
            "/v1/developments", TestContext.Current.CancellationToken);

        Assert.NotNull(page);
        Assert.Equal(2, page.Items.Length);
        Assert.Equal(2, page.Total);
        Assert.Equal("Riverside Gardens", page.Items[0].Name);
    }

    private sealed record Development(Guid Id, string Name);

    // C2 Lab 2: /developments returns a page.
    private sealed record DevelopmentPage(Development[] Items, int Page, int Size, int Total);
}
