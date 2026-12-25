using System.Security.Cryptography;
using System.Text.Json;

using HomeBuild.Testing;

using Microsoft.Playwright;

using TUnit.Playwright;

namespace HomeBuild.E2E.Tests;

/// <summary>
/// The one-time sign-ins (run by scripts/e2e-users.sh, HOMEBUILD_E2E_SIGNIN=1). Each signs in through managed login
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
        var user = (await File.ReadAllLinesAsync(file)).Select(l => l.Split(' ')).First(p => p.Length == 4 && p[0] == "a" && p[1] == role);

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

    public static string TokenPath(string role) => Path.Combine(AuthFolder(), $"{role}.token");

    /// <summary>
    /// An API access token for Bruno against a deployed environment. The dev-tools client is the only one a tool can
    /// use (public, PKCE, no password flows), so this signs in through managed login, catches the redirect to the
    /// client's localhost callback (nothing listens there) and exchanges the code.
    /// </summary>
    [Test]
    [Arguments("sales-agent")]
    [Arguments("admin")]
    [OptIn("HOMEBUILD_E2E_SIGNIN", "Run through scripts/e2e-users.sh.")]
    public async Task Save_api_token(string role)
    {
        var file = Environment.GetEnvironmentVariable("HOMEBUILD_TEST_USERS") ?? throw new InvalidOperationException("Set HOMEBUILD_TEST_USERS.");
        var loginDomain = Environment.GetEnvironmentVariable("HOMEBUILD_LOGIN_DOMAIN") ?? throw new InvalidOperationException("Set HOMEBUILD_LOGIN_DOMAIN.");
        var clientId = Environment.GetEnvironmentVariable("HOMEBUILD_DEVTOOLS_CLIENT_ID") ?? throw new InvalidOperationException("Set HOMEBUILD_DEVTOOLS_CLIENT_ID.");
        // CI's users file has no admin: only scripts/load.sh needs one, run from a machine with the full file.
        var user = (await File.ReadAllLinesAsync(file)).Select(l => l.Split(' ')).FirstOrDefault(p => p.Length == 4 && p[0] == "a" && p[1] == role);
        Skip.Unless(user is not null, $"No {role} in {file}.");
        const string callback = "http://localhost:8080/callback";

        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(verifier)));
        var code = new TaskCompletionSource<string>();
        var context = await Browser.NewContextAsync();
        var page = await context.NewPageAsync();
        await page.RouteAsync($"{callback}**", async route =>
        {
            code.TrySetResult(System.Web.HttpUtility.ParseQueryString(new Uri(route.Request.Url).Query)["code"]!);
            await route.FulfillAsync(new() { Body = "signed in" });
        });
        await page.GotoAsync($"{loginDomain}/oauth2/authorize?response_type=code&client_id={clientId}"
            + $"&redirect_uri={Uri.EscapeDataString(callback)}&scope=openid+email+profile"
            + $"&code_challenge={challenge}&code_challenge_method=S256");
        await page.GetByLabel("Email address").FillAsync(user![2]);
        await page.GetByRole(AriaRole.Textbox, new() { Name = "Password" }).FillAsync(user[3]);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).First.ClickAsync();

        using var http = new HttpClient();
        using var response = await http.PostAsync(new Uri($"{loginDomain}/oauth2/token"), new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = clientId,
                ["code"] = await code.Task.WaitAsync(TimeSpan.FromSeconds(30)),
                ["redirect_uri"] = callback,
                ["code_verifier"] = verifier,
            }));
        response.EnsureSuccessStatusCode();
        var tokens = await response.Content.ReadFromJsonAsync<JsonElement>();

        Directory.CreateDirectory(AuthFolder());
        await File.WriteAllTextAsync(TokenPath(role), tokens.GetProperty("access_token").GetString());
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}