using Amazon;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;

namespace HomeBuild.Api.Modules.Catalogue.FloorPlans;

/// <summary>
/// C5 Lab 7: floor plans go straight from the browser to S3 with a pre-signed POST, signed with a role the API assumes
/// (<c>Storage:UploadRoleArn</c>, allowed only incoming/* and floor-plans/*). Not configured → the endpoints answer 503.
/// </summary>
internal sealed class FloorPlanStorage(IConfiguration configuration, TimeProvider clock) : IDisposable
{
    public const long MaxBytes = 10 * 1024 * 1024;
    public const string ContentType = "application/pdf";
    public static readonly TimeSpan Expiry = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim gate = new(1, 1);
    private AmazonS3Client? client;
    private DateTimeOffset clientExpires;

    public string? Bucket => configuration["Storage:BucketName"];

    public bool IsConfigured => !string.IsNullOrEmpty(Bucket) && !string.IsNullOrEmpty(configuration["Storage:UploadRoleArn"]);

    public static string IncomingPrefix(Guid tenant, Guid unit) => $"incoming/{tenant}/{unit}/";

    public async Task<CreatePresignedPostResponse> PresignAsync(Guid tenant, Guid unit, TimeSpan? expiry, CancellationToken cancellationToken)
    {
        var key = $"{IncomingPrefix(tenant, unit)}{Guid.NewGuid()}.pdf";
        var s3 = await ClientAsync(cancellationToken);
        return await s3.CreatePresignedPostAsync(new CreatePresignedPostRequest
        {
            BucketName = Bucket,
            Key = key,
            Expires = clock.GetUtcNow().Add(expiry ?? Expiry).UtcDateTime,
            // AWSSDK2000: collections are null by default in SDK v4, so create them.
            Fields = new() { ["Content-Type"] = ContentType },
            Conditions =
            [
                S3PostCondition.ExactMatch("Content-Type", ContentType),
                S3PostCondition.ContentLengthRange(1, MaxBytes),
            ],
        });
    }

    public async Task<GetObjectMetadataResponse?> HeadAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            return await (await ClientAsync(cancellationToken)).GetObjectMetadataAsync(Bucket, key, cancellationToken);
        }
        catch (AmazonS3Exception e) when (e.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Forbidden)
        {
            return null;
        }
    }

    public async Task<string> MoveAsync(string incomingKey, Guid tenant, Guid unit, CancellationToken cancellationToken)
    {
        var s3 = await ClientAsync(cancellationToken);
        var target = $"floor-plans/{tenant}/{unit}/{Path.GetFileName(incomingKey)}";
        await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = Bucket, SourceKey = incomingKey, DestinationBucket = Bucket, DestinationKey = target }, cancellationToken);
        await s3.DeleteObjectAsync(Bucket, incomingKey, cancellationToken);
        return target;
    }

    public void Dispose()
    {
        client?.Dispose();
        gate.Dispose();
    }

    // The assumed role's credentials last an hour; get new ones a few minutes before they expire.
    private async Task<AmazonS3Client> ClientAsync(CancellationToken cancellationToken)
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
