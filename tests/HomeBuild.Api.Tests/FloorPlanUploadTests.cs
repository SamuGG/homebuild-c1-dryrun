using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HomeBuild.Api.Modules.Catalogue.FloorPlans;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace HomeBuild.Api.Tests;

/// <summary>
/// C5 Lab 7 acceptance tests. The S3 limits need the real bucket: opt-in with HOMEBUILD_AWS_TESTS=1, AWS credentials, and the
/// API's user-secrets Storage:BucketName / Storage:UploadRoleArn. The tenant check happens before any AWS call, so it runs in CI.
/// </summary>
public sealed class FloorPlanUploadTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly Guid Tenant = HomeBuild.Api.Tenancy.Tenants.Demo;
    private static readonly Guid Unit = Guid.Parse("0199a4f0-0000-7000-8001-000000000001");

    private static FloorPlanStorage RealStorage()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("HOMEBUILD_AWS_TESTS") == "1", "Set HOMEBUILD_AWS_TESTS=1 (and AWS credentials) to run against the real bucket.");
        var configuration = new ConfigurationBuilder().AddUserSecrets<Program>().AddEnvironmentVariables().Build();
        var storage = new FloorPlanStorage(configuration, TimeProvider.System);
        Assert.True(storage.IsConfigured, "Storage:BucketName and Storage:UploadRoleArn must be set.");
        return storage;
    }

    private static async Task<(HttpStatusCode Status, string Body)> PostAsync(Amazon.S3.Model.CreatePresignedPostResponse post, byte[] file, string contentType)
    {
        using var form = new MultipartFormDataContent();
        foreach (var (name, value) in post.Fields.Where(f => f.Key != "Content-Type"))
        {
            form.Add(new StringContent(value), name);
        }

        form.Add(new StringContent(contentType), "Content-Type");
        var part = new ByteArrayContent(file);
        part.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(part, "file", "plan.pdf"); // the file last: S3 ignores fields after it
        using var http = new HttpClient();
        using var response = await http.PostAsync(post.Url, form, TestContext.Current.CancellationToken);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Upload_over_10MB_is_rejected_by_S3()
    {
        using var storage = RealStorage();
        var post = await storage.PresignAsync(Tenant, Unit, null, TestContext.Current.CancellationToken);

        var (status, body) = await PostAsync(post, new byte[FloorPlanStorage.MaxBytes + 1], "application/pdf");

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains("<Code>EntityTooLarge</Code>", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Upload_with_wrong_content_type_is_rejected()
    {
        using var storage = RealStorage();
        var post = await storage.PresignAsync(Tenant, Unit, null, TestContext.Current.CancellationToken);

        var (status, body) = await PostAsync(post, "%PDF-1.4"u8.ToArray(), "text/html");

        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Contains("Policy Condition failed", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Expired_presigned_post_is_rejected()
    {
        using var storage = RealStorage();
        var post = await storage.PresignAsync(Tenant, Unit, TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

        var (status, body) = await PostAsync(post, "%PDF-1.4"u8.ToArray(), "application/pdf");

        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Contains("Policy expired", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Key_for_other_tenant_is_refused_by_API()
    {
        // Storage "configured" with values that are never used: the key check comes first.
        await using var api = await postgres.NewApiAsync(b => b.UseSetting("Storage:BucketName", "not-used").UseSetting("Storage:UploadRoleArn", "arn:aws:iam::000000000000:role/not-used"));
        using var admin = api.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Access("admin"));
        var otherTenant = Guid.Parse("0199a4f0-0000-7000-8004-000000000001");

        using var response = await admin.PostAsJsonAsync($"/v2/units/{Unit}/floor-plan/confirm",
            new { key = $"{FloorPlanStorage.IncomingPrefix(otherTenant, Unit)}{Guid.NewGuid()}.pdf" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
