using Amazon.CDK;
using Amazon.CDK.AWS.EC2;
using Amazon.CDK.AWS.Logs;
using Amazon.CDK.AWS.S3;
using Amazon.JSII.Runtime.Deputy;

using Cdklabs.CdkNag;

using Constructs;

namespace Infra;

/// <summary>
/// C12 Lab 1: rules that hold for every environment, enforced at synthesis the way analysers enforce code rules.
/// An error annotation fails <c>cdk synth</c> (and <c>cdk deploy</c>) before anything reaches AWS.
/// </summary>
public static class Guardrails
{
    public static void Apply(App app)
    {
        ArgumentNullException.ThrowIfNull(app);
        Aspects.Of(app).Add(new LogGroupsHaveRetention());
        Aspects.Of(app).Add(new BucketsBlockPublicAccess());
        Aspects.Of(app).Add(new NoNatGateways());
        // The AWS Solutions rules. cdk-nag 3 is a CDK validation plugin (2.x was an aspect with NagSuppressions); a finding
        // is fixed, or acknowledged in code with Validations.Of(construct).Acknowledge and a reason.
        Validations.Of(app).AddPlugins(new AwsSolutionsChecks(app));
    }

    /// <summary>C12 Lab 4: one statement with exact actions, for where a CDK grant would add wildcards.</summary>
    public static Amazon.CDK.AWS.IAM.PolicyStatement Allow(string[] actions, params string[] resources) =>
        new(new Amazon.CDK.AWS.IAM.PolicyStatementProps { Actions = actions, Resources = resources });

    /// <summary>Acknowledges (suppresses) one AWS Solutions rule on a construct and everything under it, with the reason.</summary>

    public static void Acknowledge(IConstruct scope, string rule, string reason) =>
        Validations.Of(scope).Acknowledge(new Acknowledgment { Id = $"AwsSolutions::AwsSolutions-{rule}", Reason = reason });

    /// <summary>
    /// The finding ID cdk-nag gives a wildcard resource under the files bucket when the bucket comes from the storage stack
    /// (a cross-stack reference): IAM5 reports each wildcard separately and acknowledges only the exact finding.
    /// </summary>
    public static string FilesObjects(HomeBuildEnvironment environment, string prefix)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return "IAM5[Resource::arn:aws:s3:::{\"Fn::GetStackOutput\":{\"StackName\":\"" + environment.StorageStackName
            + "\",\"Region\":\"eu-west-2\",\"OutputName\":\"PublishOutputRefFloorPlansC82CA11292AB383D\"}}/" + prefix + "]";
    }

    /// <summary>Acknowledges several findings of one rule on one construct, with one reason.</summary>
    public static void AcknowledgeAll(IConstruct scope, string reason, params string[] findings)
    {
        foreach (var finding in findings)
        {
            Acknowledge(scope, finding, reason);
        }
    }

    private sealed class LogGroupsHaveRetention : DeputyBase, IAspect
    {
        public void Visit(IConstruct node)
        {
            if (node is CfnLogGroup group && group.RetentionInDays is null)
            {
                Annotations.Of(node).AddError("Log group without retention: logs would be kept (and billed) forever. Set Retention.");
            }
        }
    }

    private sealed class BucketsBlockPublicAccess : DeputyBase, IAspect
    {
        public void Visit(IConstruct node)
        {
            if (node is not CfnBucket bucket)
            {
                return;
            }

            // The L1 property is a jsii proxy (or a token), not the typed interface: resolve it to plain values first.
            string[] settings = ["blockPublicAcls", "blockPublicPolicy", "ignorePublicAcls", "restrictPublicBuckets"];
            var block = bucket.PublicAccessBlockConfiguration is { } configuration
                ? Stack.Of(bucket).Resolve(configuration) as IDictionary<string, object>
                : null;
            if (block is null || !settings.All(s => block.TryGetValue(s, out var value) && value is true))
            {
                Annotations.Of(node).AddError("Bucket allows public access: set BlockPublicAccess = BlockPublicAccess.BLOCK_ALL.");
            }
        }
    }

    private sealed class NoNatGateways : DeputyBase, IAspect
    {
        public void Visit(IConstruct node)
        {
            if (node is CfnNatGateway)
            {
                Annotations.Of(node).AddError("NAT gateway: HomeBuild runs without one (public subnets and gateway endpoints, Lab 2).");
            }
        }
    }
}