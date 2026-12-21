using Amazon.CDK;
using Amazon.CDK.AWS.IAM;

using Constructs;

namespace Infra;

/// <summary>
/// The identity GitHub Actions uses to validate this repository's IAM policies with IAM Access Analyzer.
/// GitHub's OIDC provider (one per account) and a role only this repository's workflows can assume, allowed nothing but
/// access-analyzer:ValidatePolicy. Account-wide, so it is created once, from the staging app (dev's diff stays empty).
/// </summary>
#pragma warning disable CA1711 // CDK names stacks "...Stack" by convention
public sealed class CiStack : Stack
#pragma warning restore CA1711
{
    // GitHub issues immutable subjects for this repository (actions/oidc/customization/sub: use_immutable_subject):
    // the owner and repository carry their numeric IDs, so a renamed or re-created repository can't match.
    public const string Repository = "SamuGG@1854670/homebuild-c1-dryrun@1451662797";

    public CiStack(Construct scope, string id, IStackProps props) : base(scope, id, props)
    {
        var github = new OidcProviderNative(this, "GitHub", new OidcProviderNativeProps
        {
            Url = "https://token.actions.githubusercontent.com",
            ClientIds = ["sts.amazonaws.com"],
        });

        var role = new Role(this, "PolicyValidation", new RoleProps
        {
            RoleName = "homebuild-ci-policy-validation",
            Description = "GitHub Actions (this repository only): IAM Access Analyzer policy validation",
            MaxSessionDuration = Duration.Hours(1),
            AssumedBy = new WebIdentityPrincipal(github.OidcProviderArn, new Dictionary<string, object>
            {
                // Only the pipeline's two triggers (pr.yml and main.yml): pull requests and pushes to main. Access Analyzer warns on a wildcard sub.
                ["StringEquals"] = new Dictionary<string, object>
                {
                    ["token.actions.githubusercontent.com:aud"] = "sts.amazonaws.com",
                    ["token.actions.githubusercontent.com:sub"] = new[] { $"repo:{Repository}:pull_request", $"repo:{Repository}:ref:refs/heads/main" },
                },
            }),
        });
        role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Actions = ["access-analyzer:ValidatePolicy"],
            Resources = ["*"],
        }));
        Guardrails.Acknowledge(role, "IAM5[Resource::*]",
            "access-analyzer:ValidatePolicy has no resource-level permissions: AWS allows it only on *.");

        _ = new CfnOutput(this, "PolicyValidationRoleArn", new CfnOutputProps { Value = role.RoleArn });
    }
}