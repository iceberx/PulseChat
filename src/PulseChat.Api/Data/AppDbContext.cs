using Microsoft.EntityFrameworkCore;
using PulseChat.Api.Data.Entities;

namespace PulseChat.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<ChatMessage> Messages => Set<ChatMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Room>(entity =>
        {
            entity.HasIndex(r => r.Slug).IsUnique();
            entity.Property(r => r.Slug).HasMaxLength(64);
            entity.Property(r => r.Title).HasMaxLength(120);
        });

        modelBuilder.Entity<ChatMessage>(entity =>
        {
            entity.HasIndex(m => new { m.RoomId, m.SentAt });
            entity.Property(m => m.Author).HasMaxLength(64);
            entity.Property(m => m.Text).HasMaxLength(2000);
        });
    }
}