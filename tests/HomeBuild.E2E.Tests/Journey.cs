using Microsoft.Playwright;

namespace HomeBuild.E2E.Tests;

/// <summary>Shared set-up for the journeys: opt-in, a browser, the web app's address.</summary>
public abstract class Journey : IAsyncLifetime
{
    protected static readonly string WebUrl = Environment.GetEnvironmentVariable("HOMEBUILD_WEB_URL") ?? "http://localhost:5266";

    private IPlaywright? playwright;

    protected IBrowser Browser { get; private set; } = default!;

    public async ValueTask InitializeAsync()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("HOMEBUILD_E2E") == "1", "Set HOMEBUILD_E2E=1 with the API and web app running.");
        playwright = await Playwright.CreateAsync();
        Browser = await playwright.Chromium.LaunchAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (Browser is not null)
        {
            await Browser.DisposeAsync();
        }

        playwright?.Dispose();
        GC.SuppressFinalize(this);
    }
}
