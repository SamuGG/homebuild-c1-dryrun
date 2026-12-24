using System.Diagnostics;

using HomeBuild.Messaging;
using HomeBuild.ServiceDefaults;
using HomeBuild.Testing;

using OpenTelemetry.Trace;

namespace HomeBuild.Api.Tests;

/// <summary>
/// What the services sample: nothing for a poll that finds nothing, and everything a poll finds. These ask the sampler
/// itself, not a tracer: TUnit's HTML report listens to every source, so in a test process a dropped span is recorded anyway.
/// </summary>
public sealed class QuietPollsTests
{
    private static SamplingDecision Decide(double ratio, string name, ActivityKind kind, ActivityContext parent = default) =>
        QuietPolls.WithRatio(ratio).ShouldSample(new SamplingParameters(parent, ActivityTraceId.CreateRandom(), name, kind)).Decision;

    private static ActivityContext Parent(ActivityTraceFlags flags, bool remote) =>
        new(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), flags, isRemote: remote);

    [Test]
    public async Task Poll_and_everything_inside_it_is_dropped()
    {
        await Assert.That(Decide(1, "poll outbox", ActivityKind.Internal)).IsEqualTo(SamplingDecision.Drop);
        await Assert.That(Decide(1, "SELECT", ActivityKind.Client, Parent(ActivityTraceFlags.None, remote: false))).IsEqualTo(SamplingDecision.Drop);
    }

    [Test]
    public async Task Work_found_by_a_poll_follows_its_message()
    {
        await Assert.That(Decide(1, "publish DepositPaid", ActivityKind.Producer, Parent(ActivityTraceFlags.Recorded, remote: true)))
            .IsEqualTo(SamplingDecision.RecordAndSample);
    }

    [Test]
    public async Task Client_call_without_a_parent_is_sampled()
    {
        // The staff board's clicks: a SignalR circuit has no request behind it.
        await Assert.That(Decide(1, "GET", ActivityKind.Client)).IsEqualTo(SamplingDecision.RecordAndSample);
    }

    [Test]
    public async Task Ratio_applies_to_new_traces_only()
    {
        await Assert.That(Decide(0, "GET /units", ActivityKind.Server)).IsEqualTo(SamplingDecision.Drop);
        await Assert.That(Decide(0, "GET /units", ActivityKind.Server, Parent(ActivityTraceFlags.Recorded, remote: true)))
            .IsEqualTo(SamplingDecision.RecordAndSample);
    }

    [Test]
    public async Task Messaging_names_its_polls_as_the_sampler_expects()
    {
        using var capture = new SpanCapture();
        using var poll = MessagingTelemetry.StartPoll("queue");

        await Assert.That(poll!.OperationName).StartsWith(QuietPolls.Prefix);
    }

    [Test]
    public async Task Queue_URL_never_reaches_a_span()
    {
        using var capture = new SpanCapture();
        using var span = MessagingTelemetry.StartProcess(new ReceivedMessage("", Guid.CreateVersion7(), "DepositPaid", "", 1),
            "https://sqs.eu-west-2.amazonaws.com/111122223333/homebuild-contracts");

        await Assert.That(span!.GetTagItem("messaging.destination.name")).IsEqualTo("homebuild-contracts");
    }
}