using Microsoft.EntityFrameworkCore;
using SistemaReservas.Models;

namespace SistemaReservas.Data
{
    public class ApplicationDbContext : DbContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<Restaurant> Restaurants => Set<Restaurant>();
        public DbSet<RestaurantTable> Tables => Set<RestaurantTable>();
        public DbSet<MenuItem> MenuItems => Set<MenuItem>();
        public DbSet<MenuCategory> MenuCategories => Set<MenuCategory>();
        public DbSet<Tag> Tags => Set<Tag>();
        public DbSet<MenuItemTag> MenuItemTags => Set<MenuItemTag>();
        public DbSet<Customer> Customers => Set<Customer>();
        public DbSet<Reservation> Reservations => Set<Reservation>();
        public DbSet<NotificationLog> Notifications => Set<NotificationLog>();
        public DbSet<RoleEntity> Roles => Set<RoleEntity>();
        public DbSet<User> Users => Set<User>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<Restaurant>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Name).IsRequired().HasMaxLength(150);
                entity.Property(e => e.CuisineType).HasMaxLength(100);
            });

            modelBuilder.Entity<RestaurantTable>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => new { e.RestaurantId, e.TableNumber }).IsUnique();
                entity.HasOne(e => e.Restaurant)
                      .WithMany(r => r.Tables)
                      .HasForeignKey(e => e.RestaurantId)
                      .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<MenuCategory>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Name).IsRequired().HasMaxLength(80);
                entity.HasIndex(e => e.Name).IsUnique();
            });

            modelBuilder.Entity<Tag>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Name).IsRequired().HasMaxLength(80);
                entity.HasIndex(e => e.Name).IsUnique();
            });

            modelBuilder.Entity<MenuItem>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Price).HasPrecision(10, 2);
                entity.HasOne(e => e.Restaurant)
                      .WithMany(r => r.MenuItems)
                      .HasForeignKey(e => e.RestaurantId)
                      .OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.MenuCategory)
                      .WithMany(c => c.MenuItems)
                      .HasForeignKey(e => e.CategoryId)
                      .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<MenuItemTag>(entity =>
            {
                entity.HasKey(e => new { e.MenuItemId, e.TagId });
                entity.HasOne(e => e.MenuItem)
                      .WithMany(m => m.MenuItemTags)
                      .HasForeignKey(e => e.MenuItemId)
                      .OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(e => e.Tag)
                      .WithMany(t => t.MenuItemTags)
                      .HasForeignKey(e => e.TagId)
                      .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<Customer>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.FullName).IsRequired().HasMaxLength(150);
                entity.Property(e => e.Email).IsRequired().HasMaxLength(150);
                entity.Property(e => e.Phone).HasMaxLength(40);
                entity.HasIndex(e => e.Email).IsUnique();
            });

            modelBuilder.Entity<Reservation>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.ReservationCode).IsRequired().HasMaxLength(50);
                entity.HasIndex(e => e.ReservationCode).IsUnique();

                entity.HasOne(e => e.Restaurant)
                      .WithMany(r => r.Reservations)
                      .HasForeignKey(e => e.RestaurantId)
                      .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(e => e.Table)
                      .WithMany(t => t.Reservations)
                      .HasForeignKey(e => e.TableId)
                      .OnDelete(DeleteBehavior.SetNull);

                entity.HasOne(e => e.Customer)
                      .WithMany(c => c.Reservations)
                      .HasForeignKey(e => e.CustomerId)
                      .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<NotificationLog>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasOne(e => e.Reservation)
                      .WithMany()
                      .HasForeignKey(e => e.ReservationId)
                      .OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<RoleEntity>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Name).IsRequired().HasMaxLength(50);
                entity.HasIndex(e => e.Name).IsUnique();
            });

            modelBuilder.Entity<User>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Email).IsRequired().HasMaxLength(150);
                entity.HasIndex(e => e.Email).IsUnique();
                entity.Property(e => e.FullName).IsRequired().HasMaxLength(150);
                entity.Property(e => e.PasswordHash).IsRequired();
                entity.Property(e => e.IsActive).HasDefaultValue(true);
                entity.Property(e => e.FailedLoginAttempts).HasDefaultValue(0);
                entity.Property(e => e.ResetToken).HasMaxLength(200);
                entity.HasOne(e => e.RoleEntity)
                      .WithMany(r => r.Users)
                      .HasForeignKey(e => e.RoleId)
                      .OnDelete(DeleteBehavior.Restrict);
            });
        }
    }
}
