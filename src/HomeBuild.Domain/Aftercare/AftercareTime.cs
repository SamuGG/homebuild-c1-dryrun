namespace HomeBuild.Domain.Aftercare;

/// <summary>
/// C10 Lab 5: the aftercare time rules. Everything is decided on London dates and London wall-clock times, never by adding
/// hours to an instant: a working day is a date, and "the same local time" two working days later is a wall-clock time.
/// The caller passes the instant in (from <see cref="TimeProvider"/>); nothing here reads the clock.
/// </summary>
public sealed class AftercareTime(IReadOnlySet<DateOnly> bankHolidays)
{
    public static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    public static readonly TimeOnly VisitReminderTime = new(9, 0);

    public const int AcknowledgeWithinWorkingDays = 2;

    public static AftercareTime WithoutBankHolidays { get; } = new(new HashSet<DateOnly>());

    public bool IsWorkingDay(DateOnly date) =>
        date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !bankHolidays.Contains(date);

    public DateOnly AddWorkingDays(DateOnly date, int days)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(days);
        while (days > 0)
        {
            date = date.AddDays(1);
            if (IsWorkingDay(date))
            {
                days--;
            }
        }

        return date;
    }

    public static DateTime ToLondon(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, London).DateTime;

    public static DateOnly LondonDate(DateTimeOffset instant) => DateOnly.FromDateTime(ToLondon(instant));

    /// <summary>A London wall-clock time as an instant. In the spring gap the clock jumps an hour on; in the autumn overlap the earlier (BST) instant.</summary>
    public static DateTimeOffset FromLondon(DateOnly date, TimeOnly time)
    {
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        if (London.IsInvalidTime(local))
        {
            local = local.AddHours(1);
        }

        var offset = London.IsAmbiguousTime(local) ? London.GetAmbiguousTimeOffsets(local).Max() : London.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    /// <summary>Reported at this instant: the site manager is reminded two working days later, at the same London time.</summary>
    public DateTimeOffset AcknowledgeReminderAt(DateTimeOffset reportedAt)
    {
        var local = ToLondon(reportedAt);
        var due = AddWorkingDays(DateOnly.FromDateTime(local), AcknowledgeWithinWorkingDays);
        return FromLondon(due, TimeOnly.FromDateTime(local));
    }

    public bool IsAcknowledgeReminderDue(DateTimeOffset reportedAt, DateTimeOffset now) => now >= AcknowledgeReminderAt(reportedAt);

    /// <summary>09:00 London the day before the visit, or now if that has passed.</summary>
    public static DateTimeOffset VisitReminderAt(DateOnly visitOn, DateTimeOffset now)
    {
        var at = FromLondon(visitOn.AddDays(-1), VisitReminderTime);
        return at > now ? at : now;
    }

    /// <summary>The defects period's last day counts, by the London date.</summary>
    public static bool InDefectsPeriod(DateOnly endsOn, DateTimeOffset now) => LondonDate(now) <= endsOn;
}
