using Microsoft.EntityFrameworkCore;

namespace HotelBooking.Rooms.Internal;

public sealed class RoomsDbContext(DbContextOptions<RoomsDbContext> options) : DbContext(options)
{
    internal DbSet<RoomRow> Rooms => Set<RoomRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RoomRow>(entity =>
        {
            entity.ToTable("rooms");
            entity.HasKey(room => room.Number);
            entity.Property(room => room.Number).HasColumnName("number");
            entity.Property(room => room.Type).HasColumnName("type").IsRequired();
        });
    }
}
