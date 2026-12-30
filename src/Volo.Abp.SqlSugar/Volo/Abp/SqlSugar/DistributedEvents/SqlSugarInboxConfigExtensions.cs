using Volo.Abp.Data;
using Volo.Abp.EventBus.Distributed;

namespace Volo.Abp.SqlSugar.DistributedEvents;

/// <summary>
/// Provides SqlSugar configuration for distributed event inboxes.
/// </summary>
public static class SqlSugarInboxConfigExtensions
{
    /// <summary>
    /// Uses the given SqlSugar database context as the inbox store.
    /// </summary>
    public static void UseSqlSugar<TDbContext>(this InboxConfig inboxConfig)
        where TDbContext : class, IAbpSqlSugarDbContext, IHasSqlSugarEventInbox
    {
        inboxConfig.ImplementationType = typeof(SqlSugarDbContextEventInbox<TDbContext>);
        inboxConfig.DatabaseName = ConnectionStringNameAttribute.GetConnStringName<TDbContext>();
    }
}
