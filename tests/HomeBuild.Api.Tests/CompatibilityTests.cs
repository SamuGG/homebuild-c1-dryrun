using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Npgsql;

namespace HomeBuild.Api.Tests;

/// <summary>
/// During a deployment the previous version keeps serving against the new schema, so every migration must work for it
/// too. This runs the previous API image (HOMEBUILD_PREVIOUS_API_IMAGE: CI builds it from the base commit) against this
/// branch's migrations and calls the reads and the write the load loop uses.
/// </summary>
[ClassDataSource<PostgresFixture>(Shared = SharedType.PerTestSession)]
public sealed class CompatibilityTests(PostgresFixture postgres)
{
    private const string Riverside = "0199a4f0-0000-7000-8000-000000000001";
    private const string Unit = "0199a4f0-0000-7000-8001-000000000002";
    private const string Issuer = "homebuild-compatibility-test";

    [Test]
    public async Task Previous_version_works_with_expanded_schema()
    {
        await using var previous = await StartPreviousAsync("admin", TestTokens.DefaultSubs["admin"]);
        var (client, cancellation) = (previous.Client, TestContext.Current!.Execution.CancellationToken);

        await AssertOkAsync(await client.GetAsync("/v1/developments?pageSize=5", cancellation));
        await AssertOkAsync(await client.GetAsync($"/v1/developments/{Riverside}/units", cancellation));
        var unit = await client.GetFromJsonAsync<JsonObject>($"/v1/units/{Unit}", cancellation);
        await AssertOkAsync(await client.PutAsJsonAsync($"/v2/units/{Unit}", new { price = unit!["price"]!.GetValue<decimal>(), description = "Compatibility test" }, cancellation));
    }

    /// <summary>It writes outbox rows without the trace context, and its relay reads a table with a column it doesn't know.</summary>
    [Test]
    public async Task Previous_version_works_with_the_new_outbox_column()
    {
        await using var previous = await StartPreviousAsync("site-manager", TestTokens.SiteManagerA);
        var (client, cancellation) = (previous.Client, TestContext.Current!.Execution.CancellationToken);

        await AssertOkAsync(await client.PostAsJsonAsync($"/v2/units/{Unit}/milestones/Roof/complete", new { }, cancellation));

        await using var connection = new NpgsqlConnection(previous.ConnectionString);
        await connection.OpenAsync(cancellation);
        await using var published = new NpgsqlCommand("SELECT count(*) FROM construction.outbox_messages WHERE type = 'MilestoneCompleted' AND published_at IS NOT NULL", connection);
        await Assert.That(await OutboxTests.EventuallyAsync(async () => (long)(await published.ExecuteScalarAsync(cancellation))!, n => n == 1, cancellation)).IsEqualTo(1L);
    }

    private sealed record PreviousVersion(IContainer Container, HttpClient Client, string ConnectionString) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await Container.DisposeAsync();
        }
    }

    private async Task<PreviousVersion> StartPreviousAsync(string group, string sub)
    {
        var image = Environment.GetEnvironmentVariable("HOMEBUILD_PREVIOUS_API_IMAGE");
        // CI always sets it; a missing image there is a broken pipeline, not a reason to skip.
        if (Environment.GetEnvironmentVariable("CI") != "true")
        {
            Skip.Unless(!string.IsNullOrEmpty(image), "Set HOMEBUILD_PREVIOUS_API_IMAGE to the previous API image.");
        }

        await Assert.That(image).IsNotNullOrEmpty();
        var cancellation = TestContext.Current!.Execution.CancellationToken;

        var database = await postgres.NewDatabaseAsync();
        var app = new NpgsqlConnectionStringBuilder(await postgres.AppConnectionStringAsync(database)) { Host = "host.docker.internal" };
        var key = RandomNumberGenerator.GetBytes(32);

        var api = new ContainerBuilder(image!)
            .WithExtraHost("host.docker.internal", "host-gateway")
            .WithEnvironment("ASPNETCORE_ENVIRONMENT", "CI")
            .WithEnvironment("ASPNETCORE_HTTP_PORTS", "8080")
            .WithEnvironment("ConnectionStrings__HomeBuild", app.ConnectionString)
            .WithEnvironment("Authentication__Schemes__Bearer__ValidIssuer", Issuer)
            .WithEnvironment("Authentication__Schemes__Bearer__SigningKeys__0__Issuer", Issuer)
            .WithEnvironment("Authentication__Schemes__Bearer__SigningKeys__0__Value", Convert.ToBase64String(key))
            .WithEnvironment("Cognito__AllowedClientIds__0", TestTokens.ClientId)
            .WithPortBinding(8080, assignRandomHostPort: true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8080).ForPath("/alive")))
            .Build();
        await api.StartAsync(cancellation);

        var client = new HttpClient { BaseAddress = new Uri($"http://{api.Hostname}:{api.GetMappedPublicPort(8080)}") };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken(key, group, sub));
        return new PreviousVersion(api, client, new NpgsqlConnectionStringBuilder(app.ConnectionString) { Host = "localhost" }.ConnectionString);
    }

    private static async Task AssertOkAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        await Assert.That(response.IsSuccessStatusCode).IsTrue().Because($"{response.RequestMessage!.Method} {response.RequestMessage.RequestUri!.PathAndQuery} returned {(int)response.StatusCode}: {body[..Math.Min(body.Length, 300)]}");
    }

    /// <summary>An access token, shaped like Cognito's, signed with a key only this container trusts.</summary>
    private static string AccessToken(byte[] key, string group, string sub) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Claims = new Dictionary<string, object>
            {
                ["sub"] = sub,
                ["token_use"] = "access",
                ["client_id"] = TestTokens.ClientId,
                ["cognito:groups"] = new[] { group },
            },
            Expires = DateTime.UtcNow.AddMinutes(10),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256),
        });
}