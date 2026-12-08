using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HotelBooking.Reservations.Internal;

public sealed class PostgresIdempotencyStore(ReservationsDbContext context)
{
    public bool TryClaim(string key, string requestHash)
    {
        var row = new IdempotencyKeyRow
        {
            Key = key,
            RequestHash = requestHash
        };
        var entry = context.Set<IdempotencyKeyRow>().Add(row);
        try
        {
            context.SaveChanges();
            return true;
        }
        catch (DbUpdateException exception)
            when (exception.GetBaseException() is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: "idempotency_keys_pkey"
            })
        {
            entry.State = EntityState.Detached;
            return false;
        }
    }

    public void Complete(string key, string reservationId)
    {
        var row = context.Set<IdempotencyKeyRow>().Single(existing => existing.Key == key);
        row.ReservationId = reservationId;
        context.SaveChanges();
    }

    public StoredIdempotencyKey? Find(string key) =>
        context.Set<IdempotencyKeyRow>()
            .AsNoTracking()
            .Where(row => row.Key == key)
            .Select(row => new StoredIdempotencyKey(row.RequestHash, row.ReservationId))
            .SingleOrDefault();
}

public sealed record StoredIdempotencyKey(string RequestHash, string? ReservationId);
