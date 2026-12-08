using System.Collections.Concurrent;

using Amazon;
using Amazon.Runtime;
using Amazon.Runtime.Credentials;
using Amazon.S3;
using Amazon.S3.Model;

using Microsoft.Extensions.Options;

namespace HomeBuild.Workers.Contracts;

internal sealed class ContractOptions
{
    /// <summary>C5's bucket (HomeBuild-Storage-C5's BucketName output). Unset: documents are kept in memory (tests).</summary>
    public string? BucketName { get; set; }

    /// <summary><c>homebuild-worker-contracts</c> (Lab 1): consume the contracts queue, write <c>contracts/*</c>.</summary>
    public string? RoleArn { get; set; }

    public string? QueueUrl { get; set; }

    public string Region { get; set; } = "eu-west-2";

    public int Processors { get; set; } = 4;

    /// <summary>C9 Lab 4: the first transient retry's wait; doubles per receive.</summary>
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(10);
}

/// <summary>Where contract packs are written. A key is fixed by the reservation, so a retry overwrites, never duplicates.</summary>
internal interface IContractDocuments
{
    Task PutAsync(string key, byte[] content, CancellationToken cancellationToken);
}

internal sealed class S3ContractDocuments(IOptions<ContractOptions> options) : IContractDocuments, IDisposable
{
    private readonly AmazonS3Client s3 = new(Credentials(options.Value), RegionEndpoint.GetBySystemName(options.Value.Region));

    private static AWSCredentials Credentials(ContractOptions o) => string.IsNullOrEmpty(o.RoleArn)
        ? DefaultAWSCredentialsIdentityResolver.GetCredentials()
        : new AssumeRoleAWSCredentials(DefaultAWSCredentialsIdentityResolver.GetCredentials(), o.RoleArn, "homebuild-worker-contracts",
            new AssumeRoleAWSCredentialsOptions { DurationSeconds = 3600 });

    public async Task PutAsync(string key, byte[] content, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(content);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = options.Value.BucketName, Key = key, InputStream = stream, ContentType = "application/pdf" }, cancellationToken);
    }

    public void Dispose() => s3.Dispose();
}

internal sealed class InMemoryContractDocuments : IContractDocuments
{
    public ConcurrentDictionary<string, byte[]> Objects { get; } = new();

    /// <summary>Tests: throw instead of writing (an S3 outage).</summary>
    public Func<string, Exception?> Fail { get; set; } = _ => null;

    public Task PutAsync(string key, byte[] content, CancellationToken cancellationToken)
    {
        if (Fail(key) is { } failure)
        {
            throw failure;
        }

        Objects[key] = content;
        return Task.CompletedTask;
    }
}