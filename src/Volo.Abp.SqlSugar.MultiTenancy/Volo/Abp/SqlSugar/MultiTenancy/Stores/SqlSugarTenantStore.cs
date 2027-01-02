using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Volo.Abp.DependencyInjection;
using Volo.Abp.MultiTenancy;
using Volo.Abp.MultiTenancy.ConfigurationStore;
using Volo.Abp.SqlSugar.MultiTenancy.Internal;

namespace Volo.Abp.SqlSugar.MultiTenancy;

/// <summary>
/// 基于 appsettings（<c>Tenants</c> 节）与 SqlSugar 宿主库租户表合并配置的 ABP <see cref="ITenantStore"/> 实现。
/// </summary>
/// <remarks>
/// 合并规则：先读 appsettings 中 ABP 已绑定的 <see cref="AbpDefaultTenantStoreOptions.Tenants"/> 作为基础，
/// 再叠加数据库表 <c>AbpSqlSugarTenants</c> 的记录；同 <c>Id</c> 或同规范化名称冲突时以数据库记录为准。
/// 数据库读取使用独立的短生命周期 <c>SqlSugarClient</c>，不经过仓储、UOW 或 <c>IConnectionStringResolver</c>，
/// 因此在无 UOW 的中间件/租户解析阶段可安全调用，也不会重入多租户连接串解析器。
/// 多实例部署时进程内缓存不跨节点同步，其他节点直接改库或改配置的变更会在缓存过期后可见。
/// </remarks>
public class SqlSugarTenantStore : ITenantStore, ITransientDependency
{
    private readonly SqlSugarTenantStoreDataAccess _dataAccess;
    private readonly IOptionsMonitor<AbpDefaultTenantStoreOptions> _tenantStoreOptions;
    private readonly SqlSugarTenantStoreCache _cache;
    private readonly ITenantNormalizer _tenantNormalizer;

    /// <summary>
    /// 初始化 <see cref="SqlSugarTenantStore"/> 类的新实例。
    /// </summary>
    /// <param name="clientFactory">租户注册表专用 SqlSugar 客户端工厂。</param>
    /// <param name="tenantStoreOptions">ABP 默认租户存储选项监视器，用于读取 appsettings 的 <c>Tenants</c> 节。</param>
    /// <param name="cache">合并快照缓存。</param>
    /// <param name="tenantNormalizer">ABP 租户名规范化器。</param>
    public SqlSugarTenantStore(
        SqlSugarTenantClientFactory clientFactory,
        IOptionsMonitor<AbpDefaultTenantStoreOptions> tenantStoreOptions,
        SqlSugarTenantStoreCache cache,
        ITenantNormalizer tenantNormalizer
    )
    {
        _dataAccess = new SqlSugarTenantStoreDataAccess(clientFactory);
        _tenantStoreOptions = tenantStoreOptions;
        _cache = cache;
        _tenantNormalizer = tenantNormalizer;
    }

    /// <summary>
    /// 按租户 ID 查询合并后的租户配置（数据库优先，其次 appsettings）。
    /// </summary>
    /// <param name="id">租户 ID。</param>
    /// <returns>异步任务，完成后返回匹配的租户配置副本；两个来源均不存在时返回 <c>null</c>。</returns>
    public async Task<TenantConfiguration?> FindAsync(Guid id)
    {
        var merged = await GetMergedSnapshotAsync();
        foreach (var item in merged)
        {
            if (item.Id == id)
            {
                return SqlSugarTenantMapper.Clone(item);
            }
        }

        return null;
    }

    /// <summary>
    /// 按租户名称查询合并后的租户配置（名称先做幂等规范化；数据库同名配置优先）。
    /// </summary>
    /// <param name="normalizedName">已规范化的租户名称（传入未规范化名称时也会自动规范化）。</param>
    /// <returns>异步任务，完成后返回匹配的租户配置副本；不存在或名称为空白时返回 <c>null</c>。</returns>
    public async Task<TenantConfiguration?> FindAsync(string normalizedName)
    {
        var normalized = Normalize(normalizedName);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        var merged = await GetMergedSnapshotAsync();
        foreach (var item in merged)
        {
            if (string.Equals(item.NormalizedName, normalized, StringComparison.Ordinal))
            {
                return SqlSugarTenantMapper.Clone(item);
            }
        }

        return null;
    }

    /// <summary>
    /// 获取 appsettings 与数据库合并后的全部租户列表（优先读合并快照缓存）。
    /// </summary>
    /// <param name="includeDetails">ABP 接口预留参数；本实现始终返回完整连接串信息。</param>
    /// <returns>异步任务，完成后返回合并后的租户配置列表副本；无记录时为空列表。</returns>
    public async Task<IReadOnlyList<TenantConfiguration>> GetListAsync(bool includeDetails = false)
    {
        return SqlSugarTenantMapper.CloneList(await GetMergedSnapshotAsync());
    }

    /// <summary>
    /// 立即使当前合并快照缓存失效，下次查询重新读取 appsettings 与数据库。
    /// </summary>
    public void InvalidateCache()
    {
        _cache.Invalidate();
    }

    /// <inheritdoc />
    [Obsolete("Use FindAsync method.")]
    public TenantConfiguration? Find(Guid id)
    {
        return FindAsync(id).GetAwaiter().GetResult();
    }

    /// <inheritdoc />
    [Obsolete("Use FindAsync method.")]
    public TenantConfiguration? Find(string normalizedName)
    {
        return FindAsync(normalizedName).GetAwaiter().GetResult();
    }

    private async Task<List<TenantConfiguration>> GetMergedSnapshotAsync()
    {
        var cached = _cache.GetSnapshot();
        if (cached != null)
        {
            return cached;
        }

        var configItems =
            _tenantStoreOptions.CurrentValue.Tenants ?? Array.Empty<TenantConfiguration>();
        var records = await _dataAccess.GetListAsync();
        var dbItems = new List<TenantConfiguration>(records.Count);
        foreach (var record in records)
        {
            dbItems.Add(SqlSugarTenantMapper.ToConfiguration(record));
        }

        var merged = SqlSugarTenantMapper.MergeConfigurations(configItems, dbItems, Normalize);
        _cache.SetSnapshot(merged);
        return merged;
    }

    private string? Normalize(string? name)
    {
        return _tenantNormalizer.NormalizeName(name) ?? name?.ToUpperInvariant();
    }
}
