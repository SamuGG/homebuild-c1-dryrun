namespace HomeBuild.Domain.Tests;

/// <summary>Lab 2 Break: what records do and don't give you.</summary>
public sealed class RecordBehaviourTests
{
    private sealed record Brochure(string Title, List<string> Plots);

    [Test]
    public async Task Records_with_equal_list_contents_are_not_equal()
    {
        await Assert.That(new Brochure("Riverside", ["1", "2"])).IsNotEqualTo(new Brochure("Riverside", ["1", "2"]));
    }

    [Test]
    public async Task With_copies_share_the_same_list()
    {
        var original = new Brochure("Riverside", ["1"]);
        var copy = original with { Title = "Copy" };

        copy.Plots.Add("2");

        await Assert.That(original.Plots).IsEquivalentTo(["1", "2"]);
    }

    [Test]
    public async Task Default_unit_id_is_rejected_because_no_constructor_ran()
    {
        var id = default(UnitId);

        await Assert.That(id.Value).IsEqualTo(Guid.Empty);
        Assert.Throws<ArgumentException>(() => AUnit().WithId(id).Build());
    }
}
