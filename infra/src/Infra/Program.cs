using Amazon.CDK;

using Infra;

var app = new App();
var domainPrefix = app.Node.TryGetContext("domainPrefix") as string
    ?? throw new InvalidOperationException("Pass -c domainPrefix=homebuild-<your-name>");
// cdk runs this from infra/, so the repository root is one level up. The AppHost builds the same stacks (C11 Lab 4).
_ = HomeBuildStacks.Create(app, System.Environment.GetEnvironmentVariable("CDK_DEFAULT_ACCOUNT"), domainPrefix,
    Path.GetFullPath(".."));
app.Synth();