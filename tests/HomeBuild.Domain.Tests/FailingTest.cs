namespace HomeBuild.Domain.Tests;

public sealed class FailingTest
{
    [Fact]
    public void This_test_fails_on_purpose() => Assert.Equal(1, 2);
}
