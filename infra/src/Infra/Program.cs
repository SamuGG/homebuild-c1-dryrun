using Amazon.CDK;
using Infra;

var app = new App();
Tags.Of(app).Add("project", "homebuild");
Tags.Of(app).Add("lab", "c04");
var env = new Amazon.CDK.Environment
{
    Account = System.Environment.GetEnvironmentVariable("CDK_DEFAULT_ACCOUNT"),
    Region = "eu-west-2",
};
var domainPrefix = app.Node.TryGetContext("domainPrefix") as string
    ?? throw new InvalidOperationException("Pass -c domainPrefix=homebuild-<your-name>");
_ = new IdentityStack(app, "HomeBuild-Identity", new StackProps { Env = env }, domainPrefix);
app.Synth();
