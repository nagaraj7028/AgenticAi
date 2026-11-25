using Microsoft.EntityFrameworkCore;

namespace TravelPlanner.Api.Data;

public static class DataServiceCollectionExtensions
{
    // One Postgres database holds both relational data (EF Core) and vectors (pgvector).
    public const string ConnectionStringName = "TravelPlanner";

    public static IServiceCollection AddAppData(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        services.AddDbContext<AppDbContext>(options =>
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                // No database configured: keep working, but data is lost on restart.
                options.UseInMemoryDatabase("travelplanner");
            }
            else
            {
                options.UseNpgsql(connectionString);
            }
        });

        return services;
    }

    public static async Task InitializeDataAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        try
        {
            if (db.Database.IsRelational())
            {
                await db.Database.MigrateAsync();
            }
            else
            {
                await db.Database.EnsureCreatedAsync();
            }
        }
        catch (Exception ex) when (db.Database.IsRelational())
        {
            throw new InvalidOperationException(
                "Cannot reach Postgres. Start it with 'docker compose up -d', or remove " +
                $"ConnectionStrings:{ConnectionStringName} to use in-memory storage.", ex);
        }
    }
}
