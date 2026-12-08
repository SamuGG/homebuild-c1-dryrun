using HomeBuild.Testing;

using Microsoft.Playwright;

using TUnit.Playwright;

namespace HomeBuild.Web.Tests;

/// <summary>
/// C5 Lab 4: after a real Cognito sign-in, nothing token-like is reachable from page script. Opt-in and local only
/// (HOMEBUILD_E2E=1, the web app and API running, HOMEBUILD_TEST_USERS pointing at the generated users file inside the workspace); CI has no
/// Cognito sign-in. TUnit.Playwright's PageTest gives each test a fresh page; without PowerShell, install Chromium with
/// npx playwright@<the Microsoft.Playwright version> install chromium.
/// </summary>
public sealed class BrowserStorageTests : PageTest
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

    [Test]
    [OptIn("HOMEBUILD_E2E", "Set HOMEBUILD_E2E=1 to run against the real pool.")]
    public async Task Browser_storage_has_no_tokens()
    {
        var baseUrl = Environment.GetEnvironmentVariable("HOMEBUILD_WEB_URL") ?? "http://localhost:5266";
        var (email, password) = Buyer();

        var page = Page;
        await page.GotoAsync($"{baseUrl}/login?returnUrl=/my-home");

        // Cognito managed login: email first, then the password (the button labels vary by step).
        await page.GetByLabel("Email address").FillAsync(email);
        var next = page.GetByRole(AriaRole.Button, new() { NameRegex = new System.Text.RegularExpressions.Regex("^(Next|Sign in)$") });
        await next.First.ClickAsync();
        await page.GetByRole(AriaRole.Textbox, new() { Name = "Password" }).FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).First.ClickAsync();
        await page.WaitForURLAsync($"{baseUrl}/my-home");
        await Assert.That(await page.GetByTestId("user-email").InnerTextAsync()).IsEqualTo(email);

        var storage = await page.EvaluateAsync<string[]>("""
            () => [
              ...Object.keys(localStorage).map(k => k + "=" + localStorage.getItem(k)),
              ...Object.keys(sessionStorage).map(k => k + "=" + sessionStorage.getItem(k)),
              document.cookie
            ]
            """);
        // JWTs start with "eyJ" (base64 of '{"'); the session cookie must be invisible to script.
        foreach (var entry in storage)
        {
            await Assert.That(entry).DoesNotContain("eyJ");
        }
        await Assert.That(string.Join(";", storage)).DoesNotContain("homebuild");

        // Local development over http uses "homebuild-dev" without Secure (Safari won't keep a Secure cookie on http);
        // over https it's "__Host-homebuild" and Secure. With SaveTokens the tokens are in the cookie, so it is chunked
        // ("<name>" holds "chunks-N", then "<name>C1"…): every chunk must be HttpOnly.
        var https = baseUrl.StartsWith("https:", StringComparison.Ordinal);
        var name = https ? "__Host-homebuild" : "homebuild-dev";
        var chunks = (await page.Context.CookiesAsync()).Where(c => c.Name == name || c.Name.StartsWith(name + "C", StringComparison.Ordinal)).ToList();
        await Assert.That(chunks).IsNotEmpty();
        foreach (var cookie in chunks)
        {
            await Assert.That(cookie.HttpOnly).IsTrue().Because($"{cookie.Name} must be HttpOnly");
            await Assert.That(cookie.Secure).IsEqualTo(https);
            await Assert.That(cookie.SameSite).IsEqualTo(SameSiteAttribute.Lax);
        }

        TestContext.Current!.Output.WriteLine($"auth cookie: {chunks.Count} cookies, {chunks.Sum(c => c.Name.Length + c.Value.Length)} bytes (names + values)");
    }
}