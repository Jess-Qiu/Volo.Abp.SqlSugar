using Volo.Abp.Data;
using Volo.Abp.EventBus.Distributed;

namespace Volo.Abp.SqlSugar.DistributedEvents;

/// <summary>
/// 提供分布式事件 Inbox 的 SqlSugar 存储配置扩展。
/// </summary>
public static class SqlSugarInboxConfigExtensions
{
    /// <summary>
    /// 使用指定的 SqlSugar 数据库上下文作为 Inbox 存储。
    /// </summary>
    /// <typeparam name="TDbContext">实现 <see cref="IHasSqlSugarEventInbox"/> 的数据库上下文类型。</typeparam>
    /// <param name="inboxConfig">Inbox 配置对象。</param>
    public static void UseSqlSugar<TDbContext>(this InboxConfig inboxConfig)
        where TDbContext : class, IAbpSqlSugarDbContext, IHasSqlSugarEventInbox
    {
        inboxConfig.ImplementationType = typeof(SqlSugarDbContextEventInbox<TDbContext>);
        // 数据库名与上下文的连接串名对齐，使 Inbox 消息写入与业务数据处于同一数据库边界。
        inboxConfig.DatabaseName = ConnectionStringNameAttribute.GetConnStringName<TDbContext>();
    }
}
