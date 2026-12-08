# Welcome to your CDK C# project!

This is a blank project for CDK development with C#.

The `cdk.json` file tells the CDK Toolkit how to execute your app.

It uses the [.NET CLI](https://docs.microsoft.com/dotnet/articles/core/) to compile and execute your project.

## Useful commands

* `dotnet build src` compile this app
* `cdk deploy`       deploy this stack to your default AWS account/region
* `cdk diff`         compare deployed stack with current state
* `cdk synth`        emits the synthesized CloudFormation template
## The AppHost deploys these stacks (C11 Lab 4)

`aspire run` deploys the AppHost's own synthesis of all five stacks (`HomeBuildStacks`, shared with this CDK app) and
passes their outputs to the API, web app and workers. Before the first run, and after any change here:

```bash
cd src/HomeBuild.AppHost && dotnet run --launch-profile http -- --synth-only
cd ../../infra && npx cdk diff --strict --app ../src/HomeBuild.AppHost/cdk.out
```

The AppHost also tags each stack `AspireAppHost_SHA256`, which `cdk diff` can't show: the first `aspire run` after a
`cdk deploy` (and the reverse) updates every taggable resource's tags in place.

Stopping the AppHost deletes nothing in AWS. These stay deployed, all free at idle: the Cognito user pool and its
clients (Identity), the files bucket (Storage-C5, pay per GB stored), the SNS topic and the SQS queues with their DLQs
(Messaging), the scheduler group, the two schedules (DISABLED) and the scheduled queue (Scheduling), and the
notifications Lambda with its log group (Notifications; one-week retention). Remove them with `npx cdk destroy`.
