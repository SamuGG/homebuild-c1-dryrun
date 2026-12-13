using Amazon.CDK;
using Amazon.CDK.AWS.IAM;
using Amazon.CDK.AWS.S3;

using Constructs;

namespace Infra;

#pragma warning disable CA1711 // CDK names stacks "...Stack" by convention
public sealed class StorageStack : Stack
#pragma warning restore CA1711
{
    /// <summary>C12 Lab 3: every CfnOutput value, for other stacks (Compute) to reference.</summary>
    public Dictionary<string, string> Outputs { get; } = [];

    public Bucket Bucket { get; }

    public StorageStack(Construct scope, string id, IStackProps props, string[] webOrigins, HomeBuildEnvironment environment)
        : base(scope, id, props)
    {
        var bucket = Bucket = new Bucket(this, "FloorPlans", new BucketProps
        {
            BlockPublicAccess = BlockPublicAccess.BLOCK_ALL,
            Encryption = BucketEncryption.S3_MANAGED,
            EnforceSSL = true,
            ObjectOwnership = ObjectOwnership.BUCKET_OWNER_ENFORCED,
            Cors =
            [
                // Browsers may POST the pre-signed form from the web app only.
                new CorsRule { AllowedMethods = [HttpMethods.POST], AllowedOrigins = webOrigins, AllowedHeaders = ["*"], MaxAge = 300 },
            ],
            LifecycleRules =
            [
                new LifecycleRule { Id = "delete-unclaimed-uploads", Prefix = "incoming/", Expiration = Duration.Days(1) },
                new LifecycleRule { Id = "abort-incomplete-multipart", AbortIncompleteMultipartUploadAfter = Duration.Days(1) },
            ],
            RemovalPolicy = RemovalPolicy.DESTROY, // dev only: cdk destroy empties and deletes the bucket
            AutoDeleteObjects = true,
        });

        // The API assumes this role to sign uploads and move checked files, and can do nothing else.
        var uploadRole = new Role(this, "UploadRole", new RoleProps
        {
            // Dry run: the v1 stack on this account already owns "homebuild-api-uploads", so dev keeps its -c5 name.
            RoleName = environment.IsDev ? "homebuild-api-uploads-c5" : environment.ResourceName("api-uploads"),
            AssumedBy = new AccountRootPrincipal(),
            MaxSessionDuration = Duration.Hours(1),
        });
        uploadRole.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Sid = "SignUploadsAndReadThemForTheMove",
            Actions = ["s3:PutObject", "s3:GetObject", "s3:DeleteObject"],
            Resources = [bucket.ArnForObjects("incoming/*")],
        }));
        uploadRole.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Sid = "WriteMovedFloorPlans",
            Actions = ["s3:PutObject"],
            Resources = [bucket.ArnForObjects("floor-plans/*")],
        }));
        uploadRole.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Sid = "SignDiaryPhotoUploads", // no check-and-move: the POST policy already limits type and size
            Actions = ["s3:PutObject"],
            Resources = [bucket.ArnForObjects("diary/*")],
        }));
        uploadRole.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Sid = "SignSnagPhotoUploadsAndReads",
            Actions = ["s3:PutObject", "s3:GetObject"],
            Resources = [bucket.ArnForObjects("snags/*")],
        }));

        // autoDeleteObjects' provider role and Lambda are raw CfnResources that Tags.Of doesn't reach,
        // so the teardown tag query would miss them. Tag them directly.
        if (Node.TryFindChild("Custom::S3AutoDeleteObjectsCustomResourceProvider") is Construct provider)
        {
            foreach (var part in new[] { "Role", "Handler" })
            {
                if (provider.Node.TryFindChild(part) is CfnResource resource)
                {
                    resource.AddPropertyOverride("Tags", new[]
                    {
                        new Dictionary<string, string> { ["Key"] = "project", ["Value"] = "homebuild" },
                        new Dictionary<string, string> { ["Key"] = "env", ["Value"] = environment.Name },
                        new Dictionary<string, string> { ["Key"] = "lab", ["Value"] = environment.IsDev ? "c05" : "c12" },
                    });
                }
            }
        }

        Guardrails.Acknowledge(bucket, "S1", "Server access logs need a second bucket; uploads are traced in the app's logs, "
            + "which is enough for a demo system (design review: no hardening the demo doesn't need).");
        Guardrails.AcknowledgeAll(uploadRole, "Each statement is limited to one key prefix; object keys are made at upload time, "
            + "so a trailing wildcard is the narrowest resource.",
            "IAM5[Resource::<FloorPlansC82CA112.Arn>/incoming/*]", "IAM5[Resource::<FloorPlansC82CA112.Arn>/floor-plans/*]",
            "IAM5[Resource::<FloorPlansC82CA112.Arn>/diary/*]", "IAM5[Resource::<FloorPlansC82CA112.Arn>/snags/*]");

        _ = new CfnOutput(this, "BucketName", new CfnOutputProps { Value = bucket.BucketName });
        Outputs["BucketName"] = bucket.BucketName;
        _ = new CfnOutput(this, "UploadRoleArn", new CfnOutputProps { Value = uploadRole.RoleArn });
        Outputs["UploadRoleArn"] = uploadRole.RoleArn;
    }
}