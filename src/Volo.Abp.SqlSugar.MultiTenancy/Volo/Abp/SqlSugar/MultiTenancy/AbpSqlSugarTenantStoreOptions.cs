using System;
using System.Collections.Generic;
using SqlSugar;
using Volo.Abp.Data;
using Volo.Abp.MultiTenancy;

namespace Volo.Abp.SqlSugar.MultiTenancy;

/// <summary>
/// 基于 SqlSugar 的多租户配置 Provider（<see cref="ITenantStore"/>）选项。
/// </summary>
public class AbpSqlSugarTenantStoreOptions
{
    /// <summary>
    /// 可选的配置节名称（对应 <c>appsettings.json</c> 顶层的 <c>SqlSugarMultiTenancy</c> 节点）。
    /// </summary>
    public const string ConfigurationSectionName = "SqlSugarMultiTenancy";

    /// <summary>
    /// 租户注册表所在数据库的类型；默认 <see cref="DbType.Sqlite"/>，使用其他数据库时必须显式修改。
    /// </summary>
    public DbType DbType { get; set; } = DbType.Sqlite;

    /// <summary>
    /// 从 <c>AbpDbConnectionOptions.ConnectionStrings</c> 中读取宿主库连接串的名称；未设置显式 <see cref="ConnectionString"/> 时生效。
    /// </summary>
    public string ConnectionStringName { get; set; } =
        ConnectionStrings.DefaultConnectionStringName;

    /// <summary>
    /// 显式指定租户注册表所在库的连接串；非空时优先于 <see cref="ConnectionStringName"/>。
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// 是否启用进程内查询缓存，默认启用。
    /// </summary>
    public bool IsCacheEnabled { get; set; } = true;

    /// <summary>
    /// 缓存绝对过期时间（相对写入时刻），默认 5 分钟；多实例部署下这也是跨节点变更可见的最大延迟。
    /// </summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// 应用初始化时是否自动通过 CodeFirst 创建租户注册表；默认关闭（生产环境建议由迁移流程控制）。
    /// </summary>
    public bool AutoCreateTable { get; set; }

    /// <summary>
    /// 应用初始化时写入的种子租户列表；按 <see cref="TenantConfiguration.Id"/> 幂等插入，已存在则跳过。
    /// </summary>
    public List<TenantConfiguration> SeedTenants { get; } = new List<TenantConfiguration>();
}
