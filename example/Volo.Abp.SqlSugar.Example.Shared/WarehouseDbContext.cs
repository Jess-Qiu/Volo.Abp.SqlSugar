using System;
using System.Collections.Generic;
using SqlSugar;
using Volo.Abp.Data;
using Volo.Abp.SqlSugar.DistributedEvents;

namespace Volo.Abp.SqlSugar.Example.Shared;

/// <summary>
/// 共享数据库上下文。实现事件盒接口，供 Full 示例演示 Outbox / Inbox。
/// </summary>
[ConnectionStringName("Default")]
public class WarehouseDbContext
    : AbpSqlSugarDbContext,
        IHasSqlSugarEventOutbox,
        IHasSqlSugarEventInbox
{
    public override DbType DbType => DbType.Sqlite;

    public override IReadOnlyList<Type> GetEntityTypes()
    {
        return new[] { typeof(Warehouse), typeof(StockItem) };
    }
}
