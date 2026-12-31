using Volo.Abp.Data;
using Volo.Abp.EventBus.Distributed;

namespace Volo.Abp.SqlSugar.DistributedEvents;

/// <summary>
/// 提供分布式事件 Outbox 的 SqlSugar 存储配置扩展。
/// </summary>
public static class SqlSugarOutboxConfigExtensions
{
    /// <summary>
    /// 使用指定的 SqlSugar 数据库上下文作为 Outbox 存储。
    /// </summary>
    /// <typeparam name="TDbContext">实现 <see cref="IHasSqlSugarEventOutbox"/> 的数据库上下文类型。</typeparam>
    /// <param name="outboxConfig">Outbox 配置对象。</param>
    public static void UseSqlSugar<TDbContext>(this OutboxConfig outboxConfig)
        where TDbContext : class, IAbpSqlSugarDbContext, IHasSqlSugarEventOutbox
    {
        outboxConfig.ImplementationType = typeof(SqlSugarDbContextEventOutbox<TDbContext>);
        // 数据库名与上下文的连接串名对齐，确保业务实体变更与 Outbox 记录写入同一事务库。
        outboxConfig.DatabaseName = ConnectionStringNameAttribute.GetConnStringName<TDbContext>();
    }
}
