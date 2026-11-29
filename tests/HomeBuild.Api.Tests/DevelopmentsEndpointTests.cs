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

        var developments = await client.GetFromJsonAsync<Development[]>(
            "/developments", TestContext.Current.CancellationToken);

        Assert.NotNull(developments);
        Assert.Equal(2, developments.Length);
        Assert.Equal("Riverside Gardens", developments[0].Name);
    }

    private sealed record Development(Guid Id, string Name);
}
