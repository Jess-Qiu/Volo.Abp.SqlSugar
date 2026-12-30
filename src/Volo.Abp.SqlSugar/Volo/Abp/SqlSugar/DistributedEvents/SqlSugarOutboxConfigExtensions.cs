using Volo.Abp.Data;
using Volo.Abp.EventBus.Distributed;

namespace Volo.Abp.SqlSugar.DistributedEvents;

/// <summary>
/// Provides SqlSugar configuration for distributed event outboxes.
/// </summary>
public static class SqlSugarOutboxConfigExtensions
{
    /// <summary>
    /// Uses the given SqlSugar database context as the outbox store.
    /// </summary>
    public static void UseSqlSugar<TDbContext>(this OutboxConfig outboxConfig)
        where TDbContext : class, IAbpSqlSugarDbContext, IHasSqlSugarEventOutbox
    {
        outboxConfig.ImplementationType = typeof(SqlSugarDbContextEventOutbox<TDbContext>);
        outboxConfig.DatabaseName = ConnectionStringNameAttribute.GetConnStringName<TDbContext>();
    }
}
