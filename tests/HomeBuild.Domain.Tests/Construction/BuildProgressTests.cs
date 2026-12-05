using HomeBuild.Domain.Construction;
using static HomeBuild.Testing.TestData;

namespace HomeBuild.Domain.Tests.Construction;

/// <summary>C7 Lab 1: the rules BuildProgress holds in one transaction.</summary>
public sealed class BuildProgressTests
{
    [Test]
    public async Task Milestones_complete_in_order()
    {
        var progress = ABuildProgress().Build();
        progress.Start(Milestone.Frame);

        var early = progress.Complete(Milestone.Frame, "site-manager", Now);
        progress.Start(Milestone.Foundations);
        var first = progress.Complete(Milestone.Foundations, "site-manager", Now);
        var second = progress.Complete(Milestone.Frame, "site-manager", Now.AddDays(1));

        await Assert.That(early.Value).IsEqualTo(new OutOfOrder(Milestone.Frame, Milestone.Foundations));
        await Assert.That(first.Value).IsTypeOf<MilestoneChanged>();
        await Assert.That(second.Value).IsTypeOf<MilestoneChanged>();
        await Assert.That(progress[Milestone.Frame].Status).IsEqualTo(MilestoneStatus.Completed);
    }

    [Test]
    public async Task Cannot_complete_milestone_twice()
    {
        var progress = ABuildProgress().CompletedUpTo(Milestone.Frame).Build();

        var again = progress.Complete(Milestone.Foundations, "site-manager", Now.AddDays(5));

        await Assert.That(again.Value).IsTypeOf<MilestoneStateRefused>();
        await Assert.That(progress[Milestone.Foundations].CompletedAt).IsEqualTo(Now);
    }

    [Test]
    public async Task Practical_completion_requires_all_previous()
    {
        var progress = ABuildProgress().CompletedUpTo(Milestone.UtilitiesConnected).Started(Milestone.PracticalCompletion).Build();

        var refused = progress.Complete(Milestone.PracticalCompletion, "site-manager", Now.AddDays(30));
        progress.Start(Milestone.UtilitiesConnected);
        progress.Complete(Milestone.UtilitiesConnected, "site-manager", Now.AddDays(30));
        var done = progress.Complete(Milestone.PracticalCompletion, "site-manager", Now.AddDays(31));

        await Assert.That(refused.Value).IsEqualTo(new OutOfOrder(Milestone.PracticalCompletion, Milestone.UtilitiesConnected));
        await Assert.That(done.Value).IsTypeOf<MilestoneChanged>();
    }

    [Test]
    public async Task Completion_cannot_predate_the_previous_milestone()
    {
        var progress = ABuildProgress().CompletedUpTo(Milestone.Roof).Started(Milestone.Roof).Build();

        var refused = progress.Complete(Milestone.Roof, "site-manager", Now);

        // The builder completed Frame on day 1.
        await Assert.That(refused.Value).IsEqualTo(new CompletedBeforePrevious(Milestone.Roof, Now.AddDays(1)));
    }
}
