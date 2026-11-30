using System.Text;

namespace HomeBuild.Web.Tests;

/// <summary>C5 Lab 1 acceptance tests: the public catalogue is static SSR, and the list streams.</summary>
public sealed class CatalogueTests
{
    [Fact]
    public async Task Catalogue_pages_render_without_websocket()
    {
        await using var web = new WebFactory(new FakeCatalogue());
        using var client = web.CreateClient();

        foreach (var (page, expected) in new[] { ("/developments", "Riverside Gardens"), ($"/developments/{FakeCatalogue.Riverside}", "Riverside Gardens"), ($"/units/{FakeCatalogue.Plot1}", "Plot 1") })
        {
            var html = await client.GetStringAsync(page, TestContext.Current.CancellationToken);
            // An interactive server component would leave a "Blazor:{"type":"server"…}" marker for the circuit to pick up.
            Assert.DoesNotContain("\"type\":\"server\"", html, StringComparison.Ordinal);
            Assert.Contains(expected, html, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Development_list_streams()
    {
        var catalogue = new FakeCatalogue { HoldUnits = true };
        await using var web = new WebFactory(catalogue);
        using var client = web.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        using var response = await client.GetAsync("/developments", HttpCompletionOption.ResponseHeadersRead, ct);
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[16 * 1024];
        var seen = new StringBuilder();
        // Read until the list with its placeholder has arrived, while the units call is still held open.
        while (!seen.ToString().Contains("counting available homes", StringComparison.Ordinal))
        {
            var read = await body.ReadAsync(buffer, ct).AsTask().WaitAsync(TimeSpan.FromSeconds(10), ct);
            Assert.NotEqual(0, read);
            seen.Append(Encoding.UTF8.GetString(buffer, 0, read));
        }

        Assert.False(catalogue.UnitsGate.Task.IsCompleted);
        Assert.DoesNotContain("1 available", seen.ToString(), StringComparison.Ordinal);

        catalogue.UnitsGate.SetResult();
        var rest = await new StreamReader(body).ReadToEndAsync(ct);
        Assert.Contains("1 available", rest, StringComparison.Ordinal);
    }
}
