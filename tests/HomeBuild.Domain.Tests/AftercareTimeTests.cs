using HomeBuild.Domain.Aftercare;
using Microsoft.Extensions.Time.Testing;

namespace HomeBuild.Domain.Tests;

/// <summary>C10 Lab 5: the aftercare time rules on a fake clock. Nothing here reads the wall clock.</summary>
public sealed class AftercareTimeTests
{
    private static readonly AftercareTime Time = AftercareTime.WithoutBankHolidays;

    private static DateTimeOffset London(int year, int month, int day, int hour, int minute = 0) =>
        AftercareTime.FromLondon(new DateOnly(year, month, day), new TimeOnly(hour, minute));

    [Test]
    public async Task Reminder_due_after_two_working_days_over_weekend()
    {
        // Friday 4 December 2026, 15:30 London: reported.
        var reported = London(2026, 12, 4, 15, 30);
        var clock = new FakeTimeProvider(reported);

        clock.Advance(TimeSpan.FromDays(2)); // Sunday 15:30: two calendar days, no working days
        await Assert.That(Time.IsAcknowledgeReminderDue(reported, clock.GetUtcNow())).IsFalse();

        clock.SetUtcNow(London(2026, 12, 8, 15, 29)); // Tuesday, a minute early
        await Assert.That(Time.IsAcknowledgeReminderDue(reported, clock.GetUtcNow())).IsFalse();

        clock.Advance(TimeSpan.FromMinutes(1)); // Tuesday 15:30
        await Assert.That(Time.IsAcknowledgeReminderDue(reported, clock.GetUtcNow())).IsTrue();
        await Assert.That(Time.AcknowledgeReminderAt(reported)).IsEqualTo(London(2026, 12, 8, 15, 30));
    }

    [Test]
    public async Task Working_days_across_the_clock_change()
    {
        // Friday 26 March 2027, 14:00 GMT; the clocks go forward on Sunday 28 March. Due Tuesday 30 March, 14:00 BST (13:00 UTC).
        var reported = London(2027, 3, 26, 14);
        await Assert.That(reported).IsEqualTo(new DateTimeOffset(2027, 3, 26, 14, 0, 0, TimeSpan.Zero));

        var due = Time.AcknowledgeReminderAt(reported);

        await Assert.That(due).IsEqualTo(new DateTimeOffset(2027, 3, 30, 13, 0, 0, TimeSpan.Zero));
        await Assert.That(AftercareTime.ToLondon(due).TimeOfDay).IsEqualTo(new TimeSpan(14, 0, 0));

        // And back in October: Friday 29 October 2027 14:00 BST, clocks back on the 31st, due Tuesday 2 November 14:00 GMT.
        await Assert.That(Time.AcknowledgeReminderAt(London(2027, 10, 29, 14))).IsEqualTo(new DateTimeOffset(2027, 11, 2, 14, 0, 0, TimeSpan.Zero));
    }

    [Test]
    public async Task Bank_holidays_are_not_working_days()
    {
        var time = new AftercareTime(new HashSet<DateOnly> { new(2026, 12, 25), new(2026, 12, 28) });
        // Thursday 24 December: Friday 25th and Monday 28th are bank holidays, so Tuesday 29th, then Wednesday 30th.
        await Assert.That(time.AcknowledgeReminderAt(London(2026, 12, 24, 10))).IsEqualTo(London(2026, 12, 30, 10));
    }

    [Test]
    public async Task Visit_reminder_the_day_before_or_at_once()
    {
        var visit = new DateOnly(2026, 12, 10);
        var early = London(2026, 12, 7, 12);
        await Assert.That(AftercareTime.VisitReminderAt(visit, early)).IsEqualTo(London(2026, 12, 9, 9));

        var late = London(2026, 12, 9, 17); // the day before, after 09:00: at once
        await Assert.That(AftercareTime.VisitReminderAt(visit, late)).IsEqualTo(late);
    }

    [Test]
    public async Task Defects_period_last_day_counts_by_London_date()
    {
        var endsOn = new DateOnly(2027, 6, 30);
        // 23:30 BST on 30 June is 22:30 UTC: still the last day in London.
        await Assert.That(AftercareTime.InDefectsPeriod(endsOn, London(2027, 6, 30, 23, 30))).IsTrue();
        // 00:30 BST on 1 July is still 30 June in UTC: closed in London.
        var justAfter = London(2027, 7, 1, 0, 30);
        await Assert.That(justAfter.UtcDateTime.Day).IsEqualTo(30);
        await Assert.That(AftercareTime.InDefectsPeriod(endsOn, justAfter)).IsFalse();
    }
}
