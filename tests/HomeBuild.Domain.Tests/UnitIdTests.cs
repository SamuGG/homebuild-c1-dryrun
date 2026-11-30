namespace HomeBuild.Domain.Tests;

public sealed class UnitIdTests
{
    [Fact]
    public void UnitId_round_trips_through_ToString_and_TryParse()
    {
        var id = UnitId.New();

        Assert.True(UnitId.TryParse(id.ToString(), out var parsed));
        Assert.Equal(id, parsed);
    }
}
