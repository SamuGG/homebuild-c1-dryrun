using Amazon.S3;
using Amazon.S3.Model;
using HomeBuild.Api.Storage;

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

    // C7 Lab 4: the signing moved to the shared UploadSigner; floor plans keep their own prefix, type and size.
    private readonly UploadSigner signer = new(configuration, clock);

    public string? Bucket => signer.Bucket;

    public bool IsConfigured => signer.IsConfigured;

    public static string IncomingPrefix(Guid tenant, Guid unit) => $"incoming/{tenant}/{unit}/";

    public Task<CreatePresignedPostResponse> PresignAsync(Guid tenant, Guid unit, TimeSpan? expiry, CancellationToken cancellationToken) =>
        signer.PresignPostAsync($"{IncomingPrefix(tenant, unit)}{Guid.NewGuid()}.pdf", ContentType, MaxBytes, expiry ?? Expiry, cancellationToken);

    public async Task<GetObjectMetadataResponse?> HeadAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            return await (await signer.ClientAsync(cancellationToken)).GetObjectMetadataAsync(Bucket, key, cancellationToken);
        }
        catch (AmazonS3Exception e) when (e.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Forbidden)
        {
            return null;
        }
    }

    public async Task<string> MoveAsync(string incomingKey, Guid tenant, Guid unit, CancellationToken cancellationToken)
    {
        var s3 = await signer.ClientAsync(cancellationToken);
        var target = $"floor-plans/{tenant}/{unit}/{Path.GetFileName(incomingKey)}";
        await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = Bucket, SourceKey = incomingKey, DestinationBucket = Bucket, DestinationKey = target }, cancellationToken);
        await s3.DeleteObjectAsync(Bucket, incomingKey, cancellationToken);
        return target;
    }

    public void Dispose() => signer.Dispose();
}
