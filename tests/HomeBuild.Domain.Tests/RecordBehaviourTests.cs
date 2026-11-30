namespace HomeBuild.Domain.Tests;

/// <summary>Lab 2 Break: what records do and don't give you.</summary>
public sealed class RecordBehaviourTests
{
    private sealed record Brochure(string Title, List<string> Plots);

    [Fact]
    public void Records_with_equal_list_contents_are_not_equal() =>
        Assert.NotEqual(new Brochure("Riverside", ["1", "2"]), new Brochure("Riverside", ["1", "2"]));

    [Fact]
    public void With_copies_share_the_same_list()
    {
        var original = new Brochure("Riverside", ["1"]);
        var copy = original with { Title = "Copy" };

        copy.Plots.Add("2");

        Assert.Equal(["1", "2"], original.Plots);
    }

    [Fact]
    public void Default_unit_id_is_rejected_because_no_constructor_ran()
    {
        var id = default(UnitId);

        Assert.Equal(Guid.Empty, id.Value);
        Assert.ThrowsAny<ArgumentException>(() => new Unit(id, DevelopmentId.New(), 1, new Money(1m, "GBP")));
    }
}
