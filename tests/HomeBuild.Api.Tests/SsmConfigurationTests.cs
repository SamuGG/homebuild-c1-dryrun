using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBuild.Api.Tests;

/// <summary>
/// C4 Lab 7: outside Development, configuration comes from SSM under /homebuild/{env}/. Opt-in (HOMEBUILD_AWS_TESTS=1),
/// because CI has no AWS credentials until C12. Needs the test parameter /homebuild/staging/Lab7/TestSecret (SecureString).
/// </summary>
public sealed class SsmConfigurationTests
{
    [Test]
    public async Task Ssm_parameters_load_in_staging_configuration()
    {
        Skip.Unless(Environment.GetEnvironmentVariable("HOMEBUILD_AWS_TESTS") == "1", "Set HOMEBUILD_AWS_TESTS=1 (and AWS credentials) to run.");

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
            .UseEnvironment("Staging")
            .UseSetting("ConnectionStrings:HomeBuild", "Host=localhost;Database=unused"));
        var configuration = factory.Services.GetRequiredService<IConfiguration>();

        // The SecureString arrives decrypted; the test checks it's there without printing it.
        var secret = configuration["Lab7:TestSecret"];
        await Assert.That(string.IsNullOrEmpty(secret)).IsFalse().Because("Lab7:TestSecret did not load from /homebuild/staging/");
        await Assert.That(secret!.Length >= 32).IsTrue();
    }
}
