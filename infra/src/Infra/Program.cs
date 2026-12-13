using Amazon.CDK;

using Infra;

var app = new App();
var domainPrefix = app.Node.TryGetContext("domainPrefix") as string
    ?? throw new InvalidOperationException("Pass -c domainPrefix=homebuild-<your-name>");
// cdk runs this from infra/, so the repository root is one level up. The AppHost builds the same stacks (C11 Lab 4).
// C12 Lab 1: -c env=staging synthesises staging's stacks; without it, dev's.
var environment = HomeBuildEnvironment.FromContext(app.Node.TryGetContext("env"));
_ = HomeBuildStacks.Create(app, System.Environment.GetEnvironmentVariable("CDK_DEFAULT_ACCOUNT"), domainPrefix,
    Path.GetFullPath(".."), environment, app.Node.TryGetContext("imageTag") as string ?? "latest");
app.Synth();