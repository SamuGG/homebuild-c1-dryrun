namespace HomeBuild.Testing;

/// <summary>
/// A test that needs something CI doesn't have (AWS credentials, a browser sign-in, the running stack): skipped unless the
/// environment variable is "1", with the reason in the test report. TUnit decides at registration, so the test never starts.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class OptInAttribute(string variable, string reason) : SkipAttribute(reason)
{
    public string Variable { get; } = variable;

    public override Task<bool> ShouldSkip(TestRegisteredContext context) =>
        Task.FromResult(Environment.GetEnvironmentVariable(Variable) != "1");
}
