using System;
using System.Collections.Generic;
using SqlSugar;
using Volo.Abp.Data;

namespace Volo.Abp.SqlSugar.Example;

/// <summary>
/// 示例数据库上下文：一个连接串名（Default）+ 一组实体 + SqlSugar 数据库类型。
/// </summary>
/// <remarks>
/// <c>[ConnectionStringName("Default")]</c> 指定从 <c>AbpDbConnectionOptions.ConnectionStrings.Default</c> 读取连接串，适配层也会以该名称作为 SqlSugar 的 ConfigId。
/// </remarks>
[ConnectionStringName("Default")]
public class WarehouseDbContext : AbpSqlSugarDbContext
{
    /// <summary>
    /// 指定 SqlSugar 使用的数据库类型为 Sqlite。
    /// </summary>
    /// <value>SqlSugar 的 <c>DbType.Sqlite</c> 方言枚举值。</value>
    public override DbType DbType => DbType.Sqlite;

    /// <summary>
    /// 显式声明本上下文管理的实体类型列表。
    /// </summary>
    /// <returns>包含 <see cref="Warehouse"/> 与 <see cref="StockItem"/> 的类型列表。</returns>
    /// <remarks>基类默认可扫描程序集中带 SugarTable 特性的 IEntity 类型；显式返回列表可精确控制仓储注册与实体映射范围。</remarks>
    public override IReadOnlyList<Type> GetEntityTypes()
    {
        return new[] { typeof(Warehouse), typeof(StockItem) };
    }
}
