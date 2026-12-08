using HomeBuild.Testing;

using Microsoft.Playwright;

using TUnit.Playwright;

namespace HomeBuild.E2E.Tests;

/// <summary>
/// C6 Lab 5: the one-time sign-ins (run by scripts/e2e-users.sh, HOMEBUILD_E2E_SIGNIN=1). Each signs in through managed login
/// and saves the browser's storage state, so the journeys start signed in without the login UI.
/// </summary>
[OptIn(E2E.OptInVariable, E2E.OptInReason)]
public sealed class SignIn : BrowserTest
{
    public static string StatePath(string role) => Path.Combine(AuthFolder(), $"{role}.json");

    private static string AuthFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "HomeBuild.E2E.Tests.csproj")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir!.FullName, ".auth");
    }

    [Test]
    [Arguments("buyer")]
    [Arguments("site-manager")]
    [OptIn("HOMEBUILD_E2E_SIGNIN", "Run through scripts/e2e-users.sh.")]
    public async Task Save_signed_in_state(string role)
    {
        var file = Environment.GetEnvironmentVariable("HOMEBUILD_TEST_USERS") ?? throw new InvalidOperationException("Set HOMEBUILD_TEST_USERS.");
        var user = File.ReadLines(file).Select(l => l.Split(' ')).First(p => p.Length == 4 && p[0] == "a" && p[1] == role);

        var context = await Browser.NewContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{E2E.WebUrl}/login");
        await page.GetByLabel("Email address").FillAsync(user[2]);
        await page.GetByRole(AriaRole.Textbox, new() { Name = "Password" }).FillAsync(user[3]);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).First.ClickAsync();
        await page.WaitForURLAsync($"{E2E.WebUrl}/");
        await Assertions.Expect(page.GetByText(user[2])).ToBeVisibleAsync();

        Directory.CreateDirectory(AuthFolder());
        await context.StorageStateAsync(new() { Path = StatePath(role) });
    }
}