using Microsoft.EntityFrameworkCore;


namespace SportsReservationAPI.Models
{
    public class ReservationContext : DbContext
    {
        public ReservationContext(DbContextOptions<ReservationContext> options) : base(options)
        {
        }
        public DbSet<Team.Team> Teams { get; set; }
        public DbSet<Player.Player> Players { get; set; }
        public DbSet<User.User> Users { get; set; }
        public DbSet<Announcement.Announcement> Announcements { get; set; }
        public DbSet<Announcement.AnnouncementTarget> AnnouncementTargets { get; set; }
        public DbSet<Announcement.AnnouncementDelivery> AnnouncementDeliveries { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<User.User>(entity =>
            {
                entity.HasOne(u => u.Team)
                    .WithOne(t => t.Account)
                    .HasForeignKey<User.User>(u => u.TeamId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasIndex(u => u.TeamId)
                    .IsUnique()
                    .HasFilter("[TeamId] IS NOT NULL");

                // SQL Server rejects nvarchar(max) as an index key column — must be bounded.
                entity.Property(u => u.Username).HasMaxLength(256);

                entity.HasIndex(u => u.Username)
                    .IsUnique();
            });

            modelBuilder.Entity<Announcement.Announcement>(entity =>
            {
                entity.Property(a => a.Subject).HasMaxLength(200);
                entity.Property(a => a.Status)
                    .HasConversion<string>()
                    .HasMaxLength(20);
                entity.HasIndex(a => a.Status);

                entity.HasMany(a => a.Targets)
                    .WithOne()
                    .HasForeignKey(t => t.AnnouncementId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasMany(a => a.Deliveries)
                    .WithOne()
                    .HasForeignKey(d => d.AnnouncementId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Announcement.AnnouncementTarget>(entity =>
            {
                entity.HasKey(t => new { t.AnnouncementId, t.TeamId });
            });

            modelBuilder.Entity<Announcement.AnnouncementDelivery>(entity =>
            {
                entity.Property(d => d.Email).HasMaxLength(256);
                entity.HasIndex(d => new { d.AnnouncementId, d.Email }).IsUnique();
            });
        }
    }
}
