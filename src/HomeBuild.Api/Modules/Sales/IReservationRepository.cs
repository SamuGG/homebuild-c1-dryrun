using System.Collections.Concurrent;
using HomeBuild.Domain;

namespace HomeBuild.Api.Modules.Sales;

internal interface IReservationRepository
{
    void Add(Reservation reservation);

    Reservation? Find(ReservationId id);
}

// Thread-safe (ConcurrentDictionary) because one instance serves every request at once.
internal sealed class InMemoryReservationRepository : IReservationRepository
{
    private readonly ConcurrentDictionary<ReservationId, Reservation> _reservations = new();

    public void Add(Reservation reservation) => _reservations[reservation.Id] = reservation;

    public Reservation? Find(ReservationId id) => _reservations.GetValueOrDefault(id);
}
