using System;
using Microsoft.Extensions.Options;
using SqlSugar;
using Volo.Abp;
using Volo.Abp.Data;
using Volo.Abp.DependencyInjection;
using Volo.Abp.MultiTenancy;
using Volo.Abp.SqlSugar.Logging;

namespace Volo.Abp.SqlSugar.MultiTenancy.Internal;

/// <summary>
/// 为租户注册表的读写创建独立的短生命周期 SqlSugar 客户端。
/// </summary>
/// <remarks>
/// 这里刻意不走仓储、UOW 或 <see cref="IConnectionStringResolver"/>：连接串解析器在租户上下文下会回调 <see cref="ITenantStore"/>，
/// 若此处再次进入解析器将造成无限递归；同时绕过 UOW 可保证租户解析阶段（无 UOW 场景）也能安全读取注册表。
/// </remarks>
public class SqlSugarTenantClientFactory : ITransientDependency
{
    private readonly AbpSqlSugarTenantStoreOptions _storeOptions;
    private readonly IOptionsMonitor<AbpDbConnectionOptions> _connectionOptions;
    private readonly IAbpSqlSugarSqlLoggingInstaller? _sqlLoggingInstaller;

    /// <summary>
    /// 初始化 <see cref="SqlSugarTenantClientFactory"/> 类的新实例。
    /// </summary>
    /// <param name="storeOptions">多租户配置 Provider 的选项。</param>
    /// <param name="connectionOptions">ABP 数据库连接串选项监视器。</param>
    /// <param name="sqlLoggingInstaller">SQL 日志 AOP 安装器；为空时不安装内置 SQL 日志。</param>
    public SqlSugarTenantClientFactory(
        IOptions<AbpSqlSugarTenantStoreOptions> storeOptions,
        IOptionsMonitor<AbpDbConnectionOptions> connectionOptions,
        IAbpSqlSugarSqlLoggingInstaller? sqlLoggingInstaller = null
    )
    {
        _storeOptions = storeOptions.Value;
        _connectionOptions = connectionOptions;
        _sqlLoggingInstaller = sqlLoggingInstaller;
    }

    /// <summary>
    /// 创建一个新的独立 SqlSugar 客户端（自动关闭连接）；调用方必须使用 <c>using</c> 及时释放。
    /// </summary>
    /// <returns>指向租户注册表数据库的 <see cref="SqlSugarClient"/> 实例。</returns>
    /// <exception cref="AbpException">未能从显式配置或 <c>AbpDbConnectionOptions</c> 中取得非空连接串时抛出。</exception>
    public SqlSugarClient Create()
    {
        string? connectionString = _storeOptions.ConnectionString;
        if (
            string.IsNullOrWhiteSpace(connectionString)
            && _connectionOptions.CurrentValue.ConnectionStrings.TryGetValue(
                _storeOptions.ConnectionStringName,
                out var configured
            )
        )
        {
            connectionString = configured;
        }

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new AbpException(
                $"Tenant store connection string was not found. Set '{nameof(AbpSqlSugarTenantStoreOptions.ConnectionString)}' or configure connection string '{_storeOptions.ConnectionStringName}' in AbpDbConnectionOptions."
            );
        }

        var config = new ConnectionConfig
        {
            // 每个客户端独立 ConfigId，避免 SqlSugar 内部配置缓存跨连接复用。
            ConfigId = $"AbpSqlSugarTenantStore-{Guid.NewGuid():N}",
            DbType = _storeOptions.DbType,
            ConnectionString = connectionString,
            IsAutoCloseConnection = true,
            AopEvents = new AopEvents(),
        };
        _sqlLoggingInstaller?.Install(config);

        return new SqlSugarClient(config);
    }
}
