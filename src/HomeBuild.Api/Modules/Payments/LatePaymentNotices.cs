using System.Globalization;

using HomeBuild.Payments.Infrastructure;

namespace HomeBuild.Api.Modules.Payments;

/// <summary>
/// C8 Lab 5: Payments' published answer to "why was this buyer's payment refunded?", for My Home (Sales). Plain words for the
/// buyer, keyed by reservation; no Stripe IDs.
/// </summary>
public interface ILatePaymentNotices
{
    Task<IReadOnlyDictionary<Guid, string>> ForReservationsAsync(IReadOnlyCollection<Guid> reservationIds, CancellationToken cancellationToken);
}

internal sealed class RefundLatePaymentNotices(RefundNotices refunds) : ILatePaymentNotices
{
    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");

    public async Task<IReadOnlyDictionary<Guid, string>> ForReservationsAsync(IReadOnlyCollection<Guid> reservationIds, CancellationToken cancellationToken) =>
        (await refunds.ForReservationsAsync(reservationIds, cancellationToken)).ToDictionary(r => r.ReservationId, Words);

    private static string Words(RefundNotice refund)
    {
        // Minor units back to an amount: GBP only today (MinorUnits covers the rest when a second currency arrives).
        var amount = (refund.AmountMinor / 100m).ToString("C", Uk);
        return refund.Status == RefundStatus.Succeeded
            ? $"Your deposit of {amount} arrived after your hold had ended and the plot had been reserved by someone else, so we have refunded it. Refunds usually reach your card within 5 to 10 working days."
            : $"Your deposit of {amount} arrived after your hold had ended and the plot had been reserved by someone else. We are refunding it.";
    }
}