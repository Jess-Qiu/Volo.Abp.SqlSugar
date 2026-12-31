using System;
using System.Collections.Generic;
using SqlSugar;
using Volo.Abp.Data;
using Volo.Abp.SqlSugar.DistributedEvents;

namespace Volo.Abp.SqlSugar.Example.Shared;

/// <summary>
/// 共享数据库上下文。实现事件盒接口，供 Full 示例演示 Outbox / Inbox。
/// </summary>
/// <remarks>
/// <c>[ConnectionStringName("Default")]</c> 指定使用名为 Default 的连接字符串；
/// 实现 <see cref="IHasSqlSugarEventOutbox"/> 与 <see cref="IHasSqlSugarEventInbox"/> 后，分布式事件可与业务数据在同一事务中落库。
/// </remarks>
[ConnectionStringName("Default")]
public class WarehouseDbContext
    : AbpSqlSugarDbContext,
        IHasSqlSugarEventOutbox,
        IHasSqlSugarEventInbox
{
    /// <summary>
    /// 指定 SqlSugar 数据库类型为 <c>DbType.Sqlite</c>，用于选择对应的 SQL 方言与分页语法。
    /// </summary>
    public override DbType DbType => DbType.Sqlite;

    /// <summary>
    /// 显式声明本上下文管理的实体类型集合（仓储注册与实体映射均以该列表为准）。
    /// </summary>
    /// <returns>包含 <see cref="Warehouse"/> 与 <see cref="StockItem"/> 的实体类型列表。</returns>
    public override IReadOnlyList<Type> GetEntityTypes()
    {
        return new[] { typeof(Warehouse), typeof(StockItem) };
    }
}
