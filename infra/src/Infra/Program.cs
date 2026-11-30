using Amazon.CDK;

var app = new App();
Tags.Of(app).Add("project", "homebuild");
Tags.Of(app).Add("lab", "c04");
app.Synth();
