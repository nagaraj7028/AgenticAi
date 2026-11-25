using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using TravelPlanner.Api.Conversations;
using TravelPlanner.Api.Memories;
using TravelPlanner.Api.Trips;

namespace TravelPlanner.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<ConversationThread> Threads => Set<ConversationThread>();

    public DbSet<ConversationMessage> Messages => Set<ConversationMessage>();

    public DbSet<UserMemory> Memories => Set<UserMemory>();

    public DbSet<SavedTrip> Trips => Set<SavedTrip>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ConversationThread>(thread =>
        {
            thread.ToTable("conversation_threads");
            thread.Property(t => t.Title).HasMaxLength(100);
            // Every query is scoped to one user and sorted by recency.
            thread.HasIndex(t => new { t.UserId, t.UpdatedAt });
            thread.HasMany(t => t.Messages).WithOne().HasForeignKey(m => m.ThreadId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ConversationMessage>(message =>
        {
            message.ToTable("conversation_messages");
            message.Property(m => m.Role).HasMaxLength(16);
            message.HasIndex(m => new { m.ThreadId, m.Id });
        });

        modelBuilder.Entity<UserMemory>(memory =>
        {
            memory.ToTable("user_memories");
            memory.Property(m => m.Text).HasMaxLength(MemoryLimits.MaxTextLength);
            memory.Property(m => m.Category).HasMaxLength(20);
            memory.HasIndex(m => new { m.UserId, m.UpdatedAt });
        });

        modelBuilder.Entity<SavedTrip>(trip =>
        {
            trip.ToTable("saved_trips");
            trip.Property(t => t.Destination).HasMaxLength(100);
            trip.Property(t => t.Currency).HasMaxLength(3);
            trip.Property(t => t.Itinerary).HasColumnType("jsonb");
            trip.HasIndex(t => new { t.UserId, t.CreatedAt });
        });
    }
}

// Used by 'dotnet ef migrations add'; generating migrations doesn't connect to the database.
public sealed class AppDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=localhost;Database=design_time").Options);
}
