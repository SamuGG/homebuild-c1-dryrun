using Microsoft.Playwright;

namespace HomeBuild.Web.Tests;

/// <summary>
/// C5 Lab 4: after a real Cognito sign-in, nothing token-like is reachable from page script. Opt-in and local only
/// (HOMEBUILD_E2E=1, the web app and API running, HOMEBUILD_TEST_USERS pointing at the generated users file inside the workspace); CI has no
/// Cognito sign-in. Needs Playwright's Chromium: tests/HomeBuild.Web.Tests/bin/Debug/net11.0/playwright.sh install chromium.
/// </summary>
public sealed class BrowserStorageTests
{
    private static (string Email, string Password) Buyer()
    {
        // An explicit path (inside the workspace): passwords never live in the home folder.
        var file = Environment.GetEnvironmentVariable("HOMEBUILD_TEST_USERS")
            ?? throw new InvalidOperationException("Set HOMEBUILD_TEST_USERS to the generated users file.");
        // Lines are "<tenant> <role> <email> <password>".
        var line = File.ReadLines(file).Select(l => l.Split(' ')).First(p => p is ["a", "buyer", _, _]);
        return (line[2], line[3]);
    }

    [Fact]
    public async Task Browser_storage_has_no_tokens()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("HOMEBUILD_E2E") == "1", "Set HOMEBUILD_E2E=1 to run against the real pool.");
        var baseUrl = Environment.GetEnvironmentVariable("HOMEBUILD_WEB_URL") ?? "http://localhost:5266";
        var (email, password) = Buyer();

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync();
        await page.GotoAsync($"{baseUrl}/login?returnUrl=/my-home");

        // Cognito managed login: email first, then the password (the button labels vary by step).
        await page.GetByLabel("Email address").FillAsync(email);
        var next = page.GetByRole(AriaRole.Button, new() { NameRegex = new System.Text.RegularExpressions.Regex("^(Next|Sign in)$") });
        await next.First.ClickAsync();
        await page.GetByRole(AriaRole.Textbox, new() { Name = "Password" }).FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).First.ClickAsync();
        await page.WaitForURLAsync($"{baseUrl}/my-home");
        Assert.Equal(email, await page.GetByTestId("user-email").InnerTextAsync());

        var storage = await page.EvaluateAsync<string[]>("""
            () => [
              ...Object.keys(localStorage).map(k => k + "=" + localStorage.getItem(k)),
              ...Object.keys(sessionStorage).map(k => k + "=" + sessionStorage.getItem(k)),
              document.cookie
            ]
            """);
        // JWTs start with "eyJ" (base64 of '{"'); the session cookie must be invisible to script.
        Assert.All(storage, s => Assert.DoesNotContain("eyJ", s, StringComparison.Ordinal));
        Assert.DoesNotContain("homebuild", string.Join(";", storage), StringComparison.Ordinal);

        // Local development over http uses "homebuild-dev" without Secure (Safari won't keep a Secure cookie on http);
        // over https it's "__Host-homebuild" and Secure.
        var https = baseUrl.StartsWith("https:", StringComparison.Ordinal);
        var cookie = (await page.Context.CookiesAsync()).Single(c => c.Name == (https ? "__Host-homebuild" : "homebuild-dev"));
        Assert.True(cookie.HttpOnly);
        Assert.Equal(https, cookie.Secure);
        Assert.Equal(SameSiteAttribute.Lax, cookie.SameSite);
    }
}
