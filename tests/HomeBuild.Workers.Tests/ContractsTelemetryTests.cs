using System.Diagnostics;
using System.Text.Json;

using HomeBuild.Messaging;
using HomeBuild.Messaging.Contracts;
using HomeBuild.ServiceDefaults;
using HomeBuild.Testing;

namespace HomeBuild.Workers.Tests;

/// <summary>The span around issuing one contract.</summary>
[ClassDataSource<WorkerFixture>(Shared = SharedType.PerTestSession)]
public sealed class ContractsTelemetryTests(WorkerFixture fixture)
{
    private static readonly Guid Tenant = Guid.Parse("0199a4f0-0000-7000-8003-000000000001");

    private static ReceivedMessage DepositPaid(Guid reservation) => new("r1", Guid.CreateVersion7(), MessageTypes.DepositPaid, JsonSerializer.Serialize(
        new DepositPaidMessage(Tenant, reservation, Guid.CreateVersion7(), 100_000, "gbp", "cs_test", DateTimeOffset.UtcNow), MessageJson.Options), 1);

    // The consumer is called directly, so the test's own span carries its trace ID.
    private static Activity InTrace(SpanCapture capture) => new Activity("test").SetParentId(capture.TraceParent).Start();

    [Test]
    public async Task Issue_contract_emits_a_span_with_its_outcome(CancellationToken cancellationToken)
    {
        using var capture = new SpanCapture();
        await using var worker = await fixture.NewWorkerAsync();
        var reservation = Guid.CreateVersion7();
        var message = DepositPaid(reservation);

        using (InTrace(capture))
        {
            await worker.Consumer.ProcessAsync(message, cancellationToken);
            await worker.Consumer.ProcessAsync(message with { ReceiveCount = 2 }, cancellationToken);
        }

        var spans = capture.Named("IssueContract");
        await Assert.That(spans.Select(s => $"{s.GetTagItem(HomeBuildTelemetry.Outcome)}")).IsEquivalentTo(["issued", "duplicate"]);
        foreach (var span in spans)
        {
            await Assert.That(span.GetTagItem(HomeBuildTelemetry.ReservationId)).IsEqualTo(reservation.ToString());
            await Assert.That(span.Status).IsEqualTo(ActivityStatusCode.Unset);
            await Assert.That(TelemetryRules.PersonalData(span.TagObjects)).IsEmpty();
        }
    }

    [Test]
    public async Task A_contract_that_cannot_be_stored_is_an_error_span(CancellationToken cancellationToken)
    {
        using var capture = new SpanCapture();
        await using var worker = await fixture.NewWorkerAsync();
        worker.Documents.Fail = _ => new TimeoutException("S3 timed out.");

        using (InTrace(capture))
        {
            await Assert.That(async () => await worker.Consumer.ProcessAsync(DepositPaid(Guid.CreateVersion7()), cancellationToken)).Throws<TimeoutException>();
        }

        var span = capture.Named("IssueContract").Single();
        await Assert.That(span.Status).IsEqualTo(ActivityStatusCode.Error);
        await Assert.That(span.GetTagItem("error.type")).IsEqualTo("System.TimeoutException");
    }
}