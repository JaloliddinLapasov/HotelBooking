using Microsoft.EntityFrameworkCore;

namespace HotelBooking.Reservations.Internal;

public sealed class ReservationsDbContext(DbContextOptions<ReservationsDbContext> options)
    : DbContext(options)
{
    internal DbSet<ReservationRow> Reservations => Set<ReservationRow>();
    internal DbSet<IdempotencyKeyRow> IdempotencyKeys => Set<IdempotencyKeyRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ReservationRow>(entity =>
        {
            entity.ToTable("reservations", table =>
            {
                table.HasCheckConstraint("reservations_status_check", "status IN ('Pending', 'Confirmed', 'Cancelled')");
                table.HasCheckConstraint("reservations_dates_check", "check_out > check_in");
            });
            entity.HasKey(reservation => reservation.Id);
            entity.Property(reservation => reservation.Id).HasColumnName("id");
            entity.Property(reservation => reservation.GuestName).HasColumnName("guest_name").IsRequired();
            entity.Property(reservation => reservation.GuestEmail).HasColumnName("guest_email").IsRequired();
            entity.Property(reservation => reservation.Room).HasColumnName("room").IsRequired();
            entity.Property(reservation => reservation.CheckIn).HasColumnName("check_in");
            entity.Property(reservation => reservation.CheckOut).HasColumnName("check_out");
            entity.Property(reservation => reservation.Status).HasColumnName("status").IsRequired();
            entity.Property(reservation => reservation.SpecialRequest).HasColumnName("special_request");
            entity.Property(reservation => reservation.Version).HasColumnName("version").IsRequired();
        });

        modelBuilder.Entity<IdempotencyKeyRow>(entity =>
        {
            entity.ToTable("idempotency_keys");
            entity.HasKey(row => row.Key).HasName("idempotency_keys_pkey");
            entity.Property(row => row.Key).HasColumnName("key").IsRequired();
            entity.Property(row => row.RequestHash).HasColumnName("request_hash").IsRequired();
            entity.Property(row => row.ReservationId).HasColumnName("reservation_id");
            entity.Property(row => row.CreatedAt)
                .HasColumnName("created_at")
                .HasDefaultValueSql("now()");
        });
    }
}
