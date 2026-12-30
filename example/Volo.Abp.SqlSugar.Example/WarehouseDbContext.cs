using System;
using System.Collections.Generic;
using SqlSugar;
using Volo.Abp.Data;

namespace Volo.Abp.SqlSugar.Example;

/// <summary>
/// 示例数据库上下文：一个连接串名（Default）+ 一组实体 + SqlSugar 数据库类型。
/// </summary>
[ConnectionStringName("Default")]
public class WarehouseDbContext : AbpSqlSugarDbContext
{
    public override DbType DbType => DbType.Sqlite;

    public override IReadOnlyList<Type> GetEntityTypes()
    {
        return new[] { typeof(Warehouse), typeof(StockItem) };
    }
}
