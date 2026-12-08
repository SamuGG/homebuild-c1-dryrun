using System.Net;
using System.Net.Http.Headers;

using HomeBuild.Api.Modules.Aftercare;
using HomeBuild.Api.Storage;

using Microsoft.Extensions.Configuration;

namespace HomeBuild.Api.Tests;

/// <summary>
/// C10 Lab 4, opt-in (HOMEBUILD_AWS_TESTS=1, AWS credentials, the API's Storage:* user secrets): a photo uploaded with the
/// pre-signed POST can be read through a pre-signed GET until it expires, and never through the plain S3 URL.
/// </summary>
public sealed class SnagPhotoS3Tests
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00, 0xFF, 0xD9];

    private static async Task<UploadSigner> RealSigner()
    {
        Skip.Unless(Environment.GetEnvironmentVariable("HOMEBUILD_AWS_TESTS") == "1", "Set HOMEBUILD_AWS_TESTS=1 (and AWS credentials) to run against the real bucket.");
        var configuration = new ConfigurationBuilder().AddUserSecrets<Program>().AddEnvironmentVariables().Build();
        var signer = new UploadSigner(configuration, TimeProvider.System);
        await Assert.That(signer.IsConfigured).IsTrue().Because("Storage:BucketName and Storage:UploadRoleArn must be set.");
        return signer;
    }

    private static async Task<string> UploadAsync(UploadSigner signer, CancellationToken cancellationToken)
    {
        var key = $"{Snags.PhotoPrefix(HomeBuild.Api.Tenancy.Tenants.Demo, Guid.CreateVersion7())}{Guid.NewGuid()}.jpg";
        var post = await signer.PresignPostAsync(key, "image/jpeg", SnagPhotoEndpoints.MaxPhotoBytes, TimeSpan.FromMinutes(1), cancellationToken);
        using var form = new MultipartFormDataContent();
        foreach (var (name, value) in post.Fields)
        {
            form.Add(new StringContent(value), name);
        }

        var part = new ByteArrayContent(Jpeg);
        part.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(part, "file", "snag.jpg"); // the file last: S3 ignores fields after it
        using var http = new HttpClient();
        using var uploaded = await http.PostAsync(post.Url, form, cancellationToken);
        await Assert.That(uploaded.StatusCode).IsEqualTo(HttpStatusCode.NoContent);
        return key;
    }

    [Test]
    public async Task Signed_url_works_until_expiry(CancellationToken cancellationToken)
    {
        using var signer = await RealSigner();
        var key = await UploadAsync(signer, cancellationToken);
        var url = await signer.PresignGetAsync(key, TimeSpan.FromSeconds(3), cancellationToken);
        using var http = new HttpClient();

        using var fresh = await http.GetAsync(url, cancellationToken);
        var bytes = await fresh.Content.ReadAsByteArrayAsync(cancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken); // the URL's own lifetime, set to 3 s above, not a retry
        using var expired = await http.GetAsync(url, cancellationToken);
        var body = await expired.Content.ReadAsStringAsync(cancellationToken);
        Console.WriteLine($"SIGNED GET fresh {(int)fresh.StatusCode} ({bytes.Length} bytes), after expiry {(int)expired.StatusCode} {body[..Math.Min(body.Length, 160)]}");

        await Assert.That(fresh.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(bytes).IsEquivalentTo(Jpeg);
        await Assert.That(expired.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        await Assert.That(body).Contains("Request has expired");
    }

    [Test]
    public async Task Direct_s3_url_is_denied(CancellationToken cancellationToken)
    {
        using var signer = await RealSigner();
        var key = await UploadAsync(signer, cancellationToken);
        using var http = new HttpClient();

        using var direct = await http.GetAsync(new Uri($"https://{signer.Bucket}.s3.eu-west-2.amazonaws.com/{key}"), cancellationToken);
        var body = await direct.Content.ReadAsStringAsync(cancellationToken);
        Console.WriteLine($"DIRECT GET {(int)direct.StatusCode} {body[..Math.Min(body.Length, 120)]}");

        await Assert.That(direct.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        await Assert.That(body).Contains("AccessDenied");
    }
}