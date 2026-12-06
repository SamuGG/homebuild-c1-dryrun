using Amazon;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;

namespace HomeBuild.Api.Storage;

/// <summary>
/// C5 Lab 7, shared in C7 Lab 4: pre-signed POSTs straight from the browser to S3, signed with a role the API assumes
/// (<c>Storage:UploadRoleArn</c>). Floor plans (Catalogue) and diary photos (Construction) both use it.
/// </summary>
internal sealed class UploadSigner(IConfiguration configuration, TimeProvider clock) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private AmazonS3Client? client;
    private DateTimeOffset clientExpires;

    public string? Bucket => configuration["Storage:BucketName"];

    public bool IsConfigured => !string.IsNullOrEmpty(Bucket) && !string.IsNullOrEmpty(configuration["Storage:UploadRoleArn"]);

    /// <summary>A POST for exactly this key, this content type and at most this size; S3 refuses anything else.</summary>
    public async Task<CreatePresignedPostResponse> PresignPostAsync(string key, string contentType, long maxBytes, TimeSpan expiry, CancellationToken cancellationToken)
    {
        var s3 = await ClientAsync(cancellationToken);
        return await s3.CreatePresignedPostAsync(new CreatePresignedPostRequest
        {
            BucketName = Bucket,
            Key = key,
            Expires = clock.GetUtcNow().Add(expiry).UtcDateTime,
            // AWSSDK2000: collections are null by default in SDK v4, so create them.
            Fields = new() { ["Content-Type"] = contentType },
            Conditions =
            [
                S3PostCondition.ExactMatch("Content-Type", contentType),
                S3PostCondition.ContentLengthRange(1, maxBytes),
            ],
        });
    }

    /// <summary>C10 Lab 4: a GET for exactly this key, valid for <paramref name="expiry"/>: the bucket itself stays private.</summary>
    public async Task<Uri> PresignGetAsync(string key, TimeSpan expiry, CancellationToken cancellationToken)
    {
        var s3 = await ClientAsync(cancellationToken);
        return new Uri(await s3.GetPreSignedURLAsync(new GetPreSignedUrlRequest
        {
            BucketName = Bucket,
            Key = key,
            Verb = HttpVerb.GET,
            Expires = clock.GetUtcNow().Add(expiry).UtcDateTime,
        }));
    }

    public void Dispose()
    {
        client?.Dispose();
        gate.Dispose();
    }

    // The assumed role's credentials last an hour; get new ones a few minutes before they expire.
    public async Task<AmazonS3Client> ClientAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (client is null || clientExpires < clock.GetUtcNow().AddMinutes(5))
            {
                var region = RegionEndpoint.GetBySystemName(configuration["Storage:Region"] ?? "eu-west-2");
                using var sts = new AmazonSecurityTokenServiceClient(region);
                var assumed = await sts.AssumeRoleAsync(new AssumeRoleRequest
                {
                    RoleArn = configuration["Storage:UploadRoleArn"],
                    RoleSessionName = "homebuild-api-uploads",
                    DurationSeconds = 3600,
                }, cancellationToken);
                client?.Dispose();
                client = new AmazonS3Client(assumed.Credentials, region);
                clientExpires = assumed.Credentials.Expiration ?? clock.GetUtcNow().AddMinutes(55).UtcDateTime;
            }

            return client;
        }
        finally
        {
            gate.Release();
        }
    }
}

/// <summary>C10 Lab 4: signs short-lived GETs for private objects. A port, so tests can sign without AWS.</summary>
internal interface IObjectUrlSigner
{
    bool IsConfigured { get; }

    Task<Uri> PresignGetAsync(string key, TimeSpan expiry, CancellationToken cancellationToken);
}

internal sealed class S3ObjectUrlSigner(UploadSigner signer) : IObjectUrlSigner
{
    public bool IsConfigured => signer.IsConfigured;

    public Task<Uri> PresignGetAsync(string key, TimeSpan expiry, CancellationToken cancellationToken) => signer.PresignGetAsync(key, expiry, cancellationToken);
}
