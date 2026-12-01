using Microsoft.Playwright;

namespace HomeBuild.E2E.Tests;

/// <summary>
/// C6 Lab 5: the one-time sign-ins (run by scripts/e2e-users.sh, HOMEBUILD_E2E_SIGNIN=1). Each signs in through managed login
/// and saves the browser's storage state, so the journeys start signed in without the login UI.
/// </summary>
public sealed class SignIn : Journey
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

    [Theory]
    [InlineData("buyer")]
    [InlineData("site-manager")]
    public async Task Save_signed_in_state(string role)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("HOMEBUILD_E2E_SIGNIN") == "1", "Run through scripts/e2e-users.sh.");
        var file = Environment.GetEnvironmentVariable("HOMEBUILD_TEST_USERS") ?? throw new InvalidOperationException("Set HOMEBUILD_TEST_USERS.");
        var user = File.ReadLines(file).Select(l => l.Split(' ')).First(p => p.Length == 4 && p[0] == "a" && p[1] == role);

        var context = await Browser.NewContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync($"{WebUrl}/login");
        await page.GetByLabel("Email address").FillAsync(user[2]);
        await page.GetByRole(AriaRole.Textbox, new() { Name = "Password" }).FillAsync(user[3]);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).First.ClickAsync();
        await page.WaitForURLAsync($"{WebUrl}/");
        await Assertions.Expect(page.GetByText(user[2])).ToBeVisibleAsync();

        Directory.CreateDirectory(AuthFolder());
        await context.StorageStateAsync(new() { Path = StatePath(role) });
    }
}
