using System;
using System.Collections.Generic;
using SqlSugar;
using Volo.Abp.Data;

namespace Volo.Abp.SqlSugar;

/// <summary>
/// 第二测试上下文：与 <see cref="SqlSugarTestDbContext"/> 使用同一连接串（Default），
/// 用于验证「同连接串、不同上下文类型共享同一事务」。
/// </summary>
[ConnectionStringName("Default")]
public class SecondSqlSugarTestDbContext : AbpSqlSugarDbContext
{
    public override DbType DbType => DbType.Sqlite;

    public override IReadOnlyList<Type> GetEntityTypes()
    {
        return new[] { typeof(SecondTestEntity) };
    }
}
