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

    private static readonly string[] BootstrapRoles = ["deploy", "file-publishing", "image-publishing", "lookup"];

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

        foreach (var environment in new[] { "staging", "production" })
        {
            DeployRole(github, environment);
        }
    }

    /// <summary>
    /// What scripts/deploy.sh needs, for one environment only: the CDK bootstrap roles (cdk deploy does the rest as
    /// those), ECR push and scan results for the images, the migration task (run, watch, read its logs) and the stacks' outputs.
    /// Only a job in that GitHub environment can assume it.
    /// </summary>
    private void DeployRole(OidcProviderNative github, string environment)
    {
        var prefix = $"homebuild-{environment}";
        var role = new Role(this, $"Deploy-{environment}", new RoleProps
        {
            RoleName = $"homebuild-deploy-{environment}",
            Description = $"GitHub Actions (this repository's {environment} environment only): deploy {environment}",
            MaxSessionDuration = Duration.Hours(1),
            AssumedBy = new WebIdentityPrincipal(github.OidcProviderArn, new Dictionary<string, object>
            {
                ["StringEquals"] = new Dictionary<string, object>
                {
                    ["token.actions.githubusercontent.com:aud"] = "sts.amazonaws.com",
                    ["token.actions.githubusercontent.com:sub"] = $"repo:{Repository}:environment:{environment}",
                    // Deploys run from main only, and Access Analyzer can't read the branch out of an environment subject.
                    ["token.actions.githubusercontent.com:ref"] = "refs/heads/main",
                },
            }),
        });

        role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Actions = ["sts:AssumeRole"],
            Resources = BootstrapRoles
                .Select(r => $"arn:aws:iam::{Aws.ACCOUNT_ID}:role/cdk-hnb659fds-{r}-role-{Aws.ACCOUNT_ID}-{Aws.REGION}")
                .ToArray(),
        }));
        role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Actions = ["ecr:GetAuthorizationToken"],
            Resources = ["*"],
        }));
        role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Actions = ["ecr:BatchCheckLayerAvailability", "ecr:InitiateLayerUpload", "ecr:UploadLayerPart",
                "ecr:CompleteLayerUpload", "ecr:PutImage", "ecr:BatchGetImage", "ecr:GetDownloadUrlForLayer", "ecr:DescribeImages",
                "ecr:DescribeImageScanFindings"],
            Resources = [$"arn:aws:ecr:{Aws.REGION}:{Aws.ACCOUNT_ID}:repository/{prefix}-*"],
        }));
        if (environment == "production")
        {
            // Production verifies staging's tested images (scripts/verify-images.sh), then copies them by digest.
            role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
            {
                Actions = ["ecr:BatchGetImage", "ecr:GetDownloadUrlForLayer", "ecr:BatchCheckLayerAvailability", "ecr:DescribeImages",
                    "ecr:DescribeImageScanFindings"],
                Resources = [$"arn:aws:ecr:{Aws.REGION}:{Aws.ACCOUNT_ID}:repository/homebuild-staging-*"],
            }));
            Guardrails.Acknowledge(role, $"IAM5[Resource::arn:aws:ecr:<AWS::Region>:<AWS::AccountId>:repository/homebuild-staging-*]",
                "Staging's image repositories, read only, for promotion.");
        }
        role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Actions = ["ecs:RunTask"],
            Resources = [$"arn:aws:ecs:{Aws.REGION}:{Aws.ACCOUNT_ID}:task-definition/{prefix}-migrations:*"],
            Conditions = new Dictionary<string, object>
            {
                ["ArnEquals"] = new Dictionary<string, object>
                {
                    ["ecs:cluster"] = $"arn:aws:ecs:{Aws.REGION}:{Aws.ACCOUNT_ID}:cluster/{prefix}-migrations",
                },
            },
        }));
        role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Actions = ["ecs:DescribeTasks"],
            Resources = [$"arn:aws:ecs:{Aws.REGION}:{Aws.ACCOUNT_ID}:task/{prefix}-migrations/*"],
        }));
        role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Actions = ["iam:PassRole"],
            Resources = [$"arn:aws:iam::{Aws.ACCOUNT_ID}:role/{prefix}-migrations-task", $"arn:aws:iam::{Aws.ACCOUNT_ID}:role/{prefix}-migrations-execution"],
            Conditions = new Dictionary<string, object>
            {
                ["StringEquals"] = new Dictionary<string, object> { ["iam:PassedToService"] = "ecs-tasks.amazonaws.com" },
            },
        }));
        role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Actions = ["logs:FilterLogEvents"],
            Resources = [$"arn:aws:logs:{Aws.REGION}:{Aws.ACCOUNT_ID}:log-group:/ecs/{prefix}-migrate:*"],
        }));
        role.AddToPolicy(new PolicyStatement(new PolicyStatementProps
        {
            Actions = ["cloudformation:DescribeStacks"],
            Resources = [$"arn:aws:cloudformation:{Aws.REGION}:{Aws.ACCOUNT_ID}:stack/HomeBuild-{environment}-*/*"],
        }));

        Guardrails.Acknowledge(role, "IAM5[Resource::*]",
            "ecr:GetAuthorizationToken has no resource-level permissions: AWS allows it only on *.");
        Guardrails.Acknowledge(role, $"IAM5[Resource::arn:aws:ecr:<AWS::Region>:<AWS::AccountId>:repository/{prefix}-*]",
            "The environment's image repositories, one per app.");
        Guardrails.Acknowledge(role, $"IAM5[Resource::arn:aws:ecs:<AWS::Region>:<AWS::AccountId>:task-definition/{prefix}-migrations:*]",
            "Every revision of the migration task: each deploy registers a new one.");
        Guardrails.Acknowledge(role, $"IAM5[Resource::arn:aws:ecs:<AWS::Region>:<AWS::AccountId>:task/{prefix}-migrations/*]",
            "Task IDs are generated at run time, in the migration cluster only.");
        Guardrails.Acknowledge(role, $"IAM5[Resource::arn:aws:logs:<AWS::Region>:<AWS::AccountId>:log-group:/ecs/{prefix}-migrate:*]",
            "The migration task's log streams.");
        Guardrails.Acknowledge(role, $"IAM5[Resource::arn:aws:cloudformation:<AWS::Region>:<AWS::AccountId>:stack/HomeBuild-{environment}-*/*]",
            "The environment's stacks, whose IDs CloudFormation generates.");

        _ = new CfnOutput(this, $"DeployRoleArn{char.ToUpperInvariant(environment[0])}{environment[1..]}", new CfnOutputProps { Value = role.RoleArn });
    }
}