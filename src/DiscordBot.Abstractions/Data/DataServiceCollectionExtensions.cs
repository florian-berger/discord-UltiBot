using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DiscordBot.Abstractions.Data;

/// <summary>A context whose migrations are applied at startup, in the order of registration.</summary>
public sealed record MigrationTarget(Func<IServiceProvider, DbContext> CreateContext);

public static class DataServiceCollectionExtensions
{
    /// <summary>Registers an <see cref="IDbContextFactory{TContext}"/> and applies its migrations at startup.</summary>
    public static IServiceCollection AddBotDbContext<TContext>(this IServiceCollection services, string schema)
        where TContext : BotDbContext
    {
        services.AddDbContextFactory<TContext>((provider, options) =>
            options.UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>(), npgsql => npgsql.UseHistoryIn(schema))
                .UseSnakeCaseNamingConvention());

        return services.AddSingleton(new MigrationTarget(provider =>
            provider.GetRequiredService<IDbContextFactory<TContext>>().CreateDbContext()));
    }

    /// <summary>Options for <c>dotnet ef</c>, which only needs the model and no reachable database.</summary>
    public static DbContextOptions<TContext> CreateDesignTimeOptions<TContext>(string schema)
        where TContext : BotDbContext =>
        new DbContextOptionsBuilder<TContext>()
            .UseNpgsql("Host=design-time-only", npgsql => npgsql.UseHistoryIn(schema))
            .UseSnakeCaseNamingConvention()
            .Options;

    private static void UseHistoryIn(
        this Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder npgsql, string schema) =>
        npgsql.MigrationsHistoryTable("__ef_migrations_history", schema);
}
