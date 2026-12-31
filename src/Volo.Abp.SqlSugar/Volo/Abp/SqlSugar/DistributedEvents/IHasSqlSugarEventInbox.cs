using SqlSugar;

namespace Volo.Abp.SqlSugar.DistributedEvents;

/// <summary>
/// 由存储已接收分布式事件（Inbox）的 SqlSugar 数据库上下文实现的接口，标记上下文具备 Inbox 存储能力。
/// </summary>
public interface IHasSqlSugarEventInbox : IAbpSqlSugarDbContext
{
    /// <summary>
    /// 获取当前工作单元下对 Inbox 事件记录表（默认表名 <c>AbpEventInbox</c>）的查询对象。
    /// </summary>
    /// <value>基于当前数据库上下文 <c>Client</c> 构建的 <see cref="IncomingEventRecord"/> 查询流。</value>
    /// <remarks>默认接口属性实现直接使用 <c>Client.Queryable</c>，自动映射到 <see cref="IncomingEventRecord"/> 配置的表名。</remarks>
    ISugarQueryable<IncomingEventRecord> IncomingEvents => Client.Queryable<IncomingEventRecord>();
}
