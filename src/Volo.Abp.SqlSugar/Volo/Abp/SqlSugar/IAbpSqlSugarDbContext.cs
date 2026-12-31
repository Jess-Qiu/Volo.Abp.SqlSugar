using System;
using System.Collections.Generic;
using SqlSugar;

namespace Volo.Abp.SqlSugar;

/// <summary>
/// ABP 逻辑数据库上下文：一组实体 + 一个连接串名 + 一套 SqlSugar 连接配置。
/// 注意它不是 <see cref="SqlSugarClient"/> 本身，client 由 UOW provider 创建并注入，
/// 在同一个工作单元内按 (上下文类型, 连接串) 缓存复用。
/// </summary>
public interface IAbpSqlSugarDbContext
{
    /// <summary>
    /// 当前工作单元内唯一的 SqlSugar 客户端。UOW 之外不可使用。
    /// </summary>
    SqlSugarClient Client { get; }

    /// <summary>
    /// 连接串名称，默认取自 <see cref="Volo.Abp.Data.ConnectionStringNameAttribute"/>。
    /// </summary>
    string ConnectionStringName { get; }

    /// <summary>
    /// SqlSugar <see cref="ConnectionConfig.ConfigId"/>，默认等于 <see cref="ConnectionStringName"/>。
    /// </summary>
    object ConfigId { get; }

    /// <summary>
    /// SqlSugar 必须显式指定的数据库类型。
    /// </summary>
    DbType DbType { get; }

    /// <summary>
    /// 获取该上下文管理的实体类型集合，用于默认仓储注册。
    /// </summary>
    /// <returns>实体类型列表，可能为空集合。</returns>
    IReadOnlyList<Type> GetEntityTypes();

    /// <summary>
    /// 在 client 创建前补充连接配置（MoreSettings、ConfigureExternalServices、AopEvents 等）。
    /// </summary>
    /// <param name="config">待配置的 SqlSugar 连接配置。</param>
    void ConfigureConnection(ConnectionConfig config);

    /// <summary>
    /// client 创建完成后的钩子（安装 AOP、初始化 CodeFirst 等）。
    /// </summary>
    /// <param name="client">已创建的 SqlSugar 客户端。</param>
    void OnClientCreated(SqlSugarClient client);
}
