using SqlSugar;

namespace Volo.Abp.SqlSugar.DistributedEvents;

/// <summary>
/// 由存储待发送分布式事件（Outbox）的 SqlSugar 数据库上下文实现的接口，标记上下文具备 Outbox 存储能力。
/// </summary>
public interface IHasSqlSugarEventOutbox : IAbpSqlSugarDbContext
{
    /// <summary>
    /// 获取当前工作单元下对 Outbox 事件记录表（默认表名 <c>AbpEventOutbox</c>）的查询对象。
    /// </summary>
    /// <value>基于当前数据库上下文 <c>Client</c> 构建的 <see cref="OutgoingEventRecord"/> 查询流。</value>
    /// <remarks>默认接口属性实现直接使用 <c>Client.Queryable</c>，自动映射到 <see cref="OutgoingEventRecord"/> 配置的表名。</remarks>
    ISugarQueryable<OutgoingEventRecord> OutgoingEvents => Client.Queryable<OutgoingEventRecord>();
}
