using System;
using System.Collections.Generic;
using SqlSugar;
using Volo.Abp.Data;
using Volo.Abp.SqlSugar.DistributedEvents;

namespace Volo.Abp.SqlSugar;

/// <summary>
/// 主测试上下文：与第二上下文共享同一连接串，用于验证 UOW 内的事务共享。
/// </summary>
[ConnectionStringName("Default")]
public class SqlSugarTestDbContext
    : AbpSqlSugarDbContext,
        IHasSqlSugarEventOutbox,
        IHasSqlSugarEventInbox
{
    public override DbType DbType => DbType.Sqlite;

    public override IReadOnlyList<Type> GetEntityTypes()
    {
        return new[] { typeof(TestEntity), typeof(SecondTestEntity) };
    }
}
