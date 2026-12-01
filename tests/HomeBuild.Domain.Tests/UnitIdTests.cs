namespace HomeBuild.Domain.Tests;

public sealed class UnitIdTests
{
    [Test]
    public async Task UnitId_round_trips_through_ToString_and_TryParse()
    {
        var id = UnitId.New();

        await Assert.That(UnitId.TryParse(id.ToString(), out var parsed)).IsTrue();
        await Assert.That(parsed).IsEqualTo(id);
    }
}
