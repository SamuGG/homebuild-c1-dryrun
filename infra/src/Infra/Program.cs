using Amazon.CDK;
using Infra;

var app = new App();
Tags.Of(app).Add("project", "homebuild");
Tags.Of(app).Add("lab", "c09");
var env = new Amazon.CDK.Environment
{
    Account = System.Environment.GetEnvironmentVariable("CDK_DEFAULT_ACCOUNT"),
    Region = "eu-west-2",
};
var domainPrefix = app.Node.TryGetContext("domainPrefix") as string
    ?? throw new InvalidOperationException("Pass -c domainPrefix=homebuild-<your-name>");
_ = new IdentityStack(app, "HomeBuild-Identity", new StackProps { Env = env }, domainPrefix);
// C5 Lab 7. Dry run on a shared account: deployed as HomeBuild-Storage-C5 (an older HomeBuild-Storage exists).
var storage = new StorageStack(app, "HomeBuild-Storage-C5", new StackProps { Env = env }, webOrigins: ["http://localhost:5266"]);
var messaging = new MessagingStack(app, "HomeBuild-Messaging", new StackProps { Env = env }, storage.Bucket.BucketName);
_ = new SchedulingStack(app, "HomeBuild-Scheduling", new StackProps { Env = env }, messaging.ApiRole);
_ = new NotificationsStack(app, "HomeBuild-Notifications", new StackProps { Env = env }, messaging.Notifications, messaging.ApiRole, storage.Bucket.BucketName);
app.Synth();
