using System.Text;

namespace HomeBuild.Web.Tests;

/// <summary>C5 Lab 1 acceptance tests: the public catalogue is static SSR, and the list streams.</summary>
public sealed class CatalogueTests
{
    [Test]
    public async Task Catalogue_pages_render_without_websocket(CancellationToken cancellationToken)
    {
        await using var web = new WebFactory(new FakeCatalogue());
        using var client = web.CreateClient();

        foreach (var (page, expected) in new[] { ("/developments", "Riverside Gardens"), ($"/developments/{FakeCatalogue.Riverside}", "Riverside Gardens"), ($"/units/{FakeCatalogue.Plot1}", "Plot 1") })
        {
            var html = await client.GetStringAsync(page, cancellationToken);
            // An interactive server component would leave a "Blazor:{"type":"server"…}" marker for the circuit to pick up.
            await Assert.That(html).DoesNotContain("\"type\":\"server\"");
            await Assert.That(html).Contains(expected);
        }
    }

    [Test]
    public async Task Development_list_streams(CancellationToken cancellationToken)
    {
        var catalogue = new FakeCatalogue { HoldUnits = true };
        await using var web = new WebFactory(catalogue);
        using var client = web.CreateClient();
        var ct = cancellationToken;

        using var response = await client.GetAsync("/developments", HttpCompletionOption.ResponseHeadersRead, ct);
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[16 * 1024];
        var seen = new StringBuilder();
        // Read until the list with its placeholder has arrived, while the units call is still held open.
        while (!seen.ToString().Contains("counting available homes", StringComparison.Ordinal))
        {
            var read = await body.ReadAsync(buffer, ct).AsTask().WaitAsync(TimeSpan.FromSeconds(10), ct);
            await Assert.That(read).IsNotEqualTo(0);
            seen.Append(Encoding.UTF8.GetString(buffer, 0, read));
        }

        await Assert.That(catalogue.UnitsGate.Task.IsCompleted).IsFalse();
        await Assert.That(seen.ToString()).DoesNotContain("1 available");

        catalogue.UnitsGate.SetResult();
        var rest = await new StreamReader(body).ReadToEndAsync(ct);
        await Assert.That(rest).Contains("1 available");
    }
}
