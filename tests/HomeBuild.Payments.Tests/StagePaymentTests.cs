using HomeBuild.Domain;
using HomeBuild.Domain.Construction;

using Microsoft.Extensions.Time.Testing;

namespace HomeBuild.Payments.Tests;

/// <summary>C7 Lab 6: MarkPaid in the core, with the fake gateway and an in-memory store (the host registers it in C8).</summary>
public sealed class StagePaymentTests
{
    private static readonly UnitId Unit = UnitId.New();
    private static readonly StagePaymentDue RoofDue = new(Unit, Milestone.Roof, new Money(79_500m, "GBP"), new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));

    [Test]
    public async Task Stage_payment_is_charged_once(CancellationToken cancellationToken)
    {
        var store = new InMemoryPaymentStore();
        await store.TryRecordDueAsync(RoofDue, cancellationToken);
        var gateway = new FakePaymentGateway();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var payer = StagePayments.CreatePayer(gateway, store, clock);

        var first = await payer.MarkPaidAsync(new MarkPaid(Unit, Milestone.Roof, "key-1"), cancellationToken);
        var second = await payer.MarkPaidAsync(new MarkPaid(Unit, Milestone.Roof, "key-2"), cancellationToken);

        await Assert.That(first).IsEqualTo(new StagePaid(Unit, Milestone.Roof, new Money(79_500m, "GBP"), "pay_1", clock.GetUtcNow()));
        await Assert.That(second).IsEqualTo(new StageAlreadyPaid(Unit, Milestone.Roof));
        await Assert.That(gateway.Charges).IsEqualTo(1);
        await Assert.That((await store.FindAsync(Unit, Milestone.Roof, cancellationToken))!.PaymentReference).IsEqualTo("pay_1");
    }

    [Test]
    public async Task Declined_charge_leaves_the_payment_due(CancellationToken cancellationToken)
    {
        var store = new InMemoryPaymentStore();
        await store.TryRecordDueAsync(RoofDue, cancellationToken);
        var payer = StagePayments.CreatePayer(new FakePaymentGateway("card_declined"), store, new FakeTimeProvider());

        var result = await payer.MarkPaidAsync(new MarkPaid(Unit, Milestone.Roof, "key-1"), cancellationToken);

        await Assert.That(result).IsEqualTo(new StagePaymentDeclined("card_declined"));
        await Assert.That((await store.FindAsync(Unit, Milestone.Roof, cancellationToken))!.IsPaid).IsFalse();
    }

    [Test]
    public async Task Nothing_to_pay_when_no_stage_payment_is_due(CancellationToken cancellationToken)
    {
        var gateway = new FakePaymentGateway();
        var payer = StagePayments.CreatePayer(gateway, new InMemoryPaymentStore(), new FakeTimeProvider());

        var result = await payer.MarkPaidAsync(new MarkPaid(Unit, Milestone.Frame, "key-1"), cancellationToken);

        await Assert.That(result).IsEqualTo(new NoStagePaymentDue(Unit, Milestone.Frame));
        await Assert.That(gateway.Charges).IsEqualTo(0);
    }
}

/// <summary>C7 Lab 6 comparison feature, in the core: overdue means unpaid for more than the 28-day terms.</summary>
public sealed class OverdueStagePaymentTests
{
    [Test]
    public async Task Only_unpaid_payments_past_their_terms_are_overdue(CancellationToken cancellationToken)
    {
        var store = new InMemoryPaymentStore();
        var asOf = new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
        var unit = UnitId.New();
        var gbp = new Money(10_000m, "GBP");
        await store.TryRecordDueAsync(new StagePaymentDue(unit, Milestone.Foundations, gbp, asOf.AddDays(-40)), cancellationToken); // overdue 12 days
        await store.TryRecordDueAsync(new StagePaymentDue(unit, Milestone.Frame, gbp, asOf.AddDays(-28)), cancellationToken);       // due today, not overdue
        await store.TryRecordDueAsync(new StagePaymentDue(unit, Milestone.Roof, gbp, asOf.AddDays(-60)), cancellationToken);        // paid
        await store.MarkPaidAsync(unit, Milestone.Roof, "pay_1", asOf.AddDays(-50), cancellationToken);

        var overdue = await StagePayments.CreateOverdue(store).ListAsync(asOf, cancellationToken);

        await Assert.That(overdue).IsEquivalentTo([new OverdueStagePayment(unit, Milestone.Foundations, gbp, asOf.AddDays(-40), 12)]);
    }
}