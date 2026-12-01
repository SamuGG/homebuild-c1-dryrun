namespace HomeBuild.E2E.Tests;

/// <summary>Where the journeys run: the web app started locally (HOMEBUILD_WEB_URL to point elsewhere).</summary>
internal static class E2E
{
    public static readonly string WebUrl = Environment.GetEnvironmentVariable("HOMEBUILD_WEB_URL") ?? "http://localhost:5266";

    public const string OptInVariable = "HOMEBUILD_E2E";

    public const string OptInReason = "Set HOMEBUILD_E2E=1 with the API and web app running.";
}
