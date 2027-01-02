using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Volo.Abp.DependencyInjection;
using Volo.Abp.MultiTenancy;
using Volo.Abp.MultiTenancy.ConfigurationStore;
using Volo.Abp.SqlSugar.MultiTenancy.Internal;

namespace Volo.Abp.SqlSugar.MultiTenancy;

/// <summary>
/// 多租户配置 Provider 的合并快照缓存，负责在 CRUD 写入或 appsettings 热更新时按代数整体失效。
/// </summary>
/// <remarks>
/// 作为单例注册一次并订阅 <see cref="AbpDefaultTenantStoreOptions"/> 的变更通知（对应对应的 <c>Tenants</c> 配置节），
/// 避免 Transient Store 反复订阅造成内存泄漏；本实例随 DI 容器释放而取消订阅。
/// </remarks>
public class SqlSugarTenantStoreCache : ISingletonDependency, IDisposable
{
    private readonly IMemoryCache _memoryCache;
    private readonly AbpSqlSugarTenantStoreOptions _storeOptions;
    private readonly IDisposable? _subscription;
    private int _generation;

    /// <summary>
    /// 初始化合并快照缓存并订阅配置变更。
    /// </summary>
    /// <param name="memoryCache">进程内内存缓存。</param>
    /// <param name="storeOptions">多租户配置 Provider 选项。</param>
    /// <param name="tenantStoreOptionsMonitor">ABP 默认租户存储选项监视器（承载 <c>Tenants</c> 配置节）。</param>
    public SqlSugarTenantStoreCache(
        IMemoryCache memoryCache,
        IOptions<AbpSqlSugarTenantStoreOptions> storeOptions,
        IOptionsMonitor<AbpDefaultTenantStoreOptions> tenantStoreOptionsMonitor
    )
    {
        _memoryCache = memoryCache;
        _storeOptions = storeOptions.Value;
        _subscription = tenantStoreOptionsMonitor.OnChange((_, _) => Invalidate());
    }

    /// <summary>
    /// 读取当前代数下的合并快照（深拷贝），缓存未开启或未命中时返回 <c>null</c>。
    /// </summary>
    /// <returns>缓存中的合并租户列表副本；未命中或缓存已禁用时为 <c>null</c>。</returns>
    public List<TenantConfiguration>? GetSnapshot()
    {
        if (!_storeOptions.IsCacheEnabled)
        {
            return null;
        }

        if (
            _memoryCache.TryGetValue(CurrentKey, out var cached)
            && cached is List<TenantConfiguration> snapshot
        )
        {
            return SqlSugarTenantMapper.CloneList(snapshot);
        }

        return null;
    }

    /// <summary>
    /// 写入当前代数下的合并快照。
    /// </summary>
    /// <param name="items">已合并完成的租户配置列表。</param>
    public void SetSnapshot(List<TenantConfiguration> items)
    {
        if (_storeOptions.IsCacheEnabled)
        {
            _memoryCache.Set(
                CurrentKey,
                SqlSugarTenantMapper.CloneList(items),
                _storeOptions.CacheDuration
            );
        }
    }

    /// <summary>
    /// 递增缓存代数使后续读取重新合并 appsettings 与数据库数据。
    /// </summary>
    /// <remarks>旧代数键不主动枚举清理，由其自身的 <see cref="AbpSqlSugarTenantStoreOptions.CacheDuration"/> 到期自然回收。</remarks>
    public void Invalidate()
    {
        Interlocked.Increment(ref _generation);
    }

    /// <summary>
    /// 取消对配置变更通知的订阅。
    /// </summary>
    public void Dispose()
    {
        _subscription?.Dispose();
    }

    private string CurrentKey =>
        $"Volo.Abp.SqlSugar.MultiTenancy:merged:{Volatile.Read(ref _generation)}";
}
