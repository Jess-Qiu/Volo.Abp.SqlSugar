using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Volo.Abp.DependencyInjection;
using Volo.Abp.MultiTenancy;
using Volo.Abp.SqlSugar.MultiTenancy.Internal;

namespace Volo.Abp.SqlSugar.MultiTenancy;

/// <summary>
/// 负责租户注册表的 CodeFirst 建表与种子租户幂等写入。
/// </summary>
public class SqlSugarTenantStoreInitializer : ITransientDependency
{
    private readonly SqlSugarTenantStoreDataAccess _dataAccess;
    private readonly AbpSqlSugarTenantStoreOptions _options;
    private readonly SqlSugarTenantManager _manager;
    private readonly ITenantNormalizer _tenantNormalizer;

    /// <summary>
    /// 初始化 <see cref="SqlSugarTenantStoreInitializer"/> 类的新实例。
    /// </summary>
    /// <param name="clientFactory">租户注册表专用 SqlSugar 客户端工厂。</param>
    /// <param name="storeOptions">多租户配置 Provider 的选项。</param>
    /// <param name="manager">租户管理 CRUD 服务。</param>
    /// <param name="tenantNormalizer">ABP 租户名规范化器。</param>
    public SqlSugarTenantStoreInitializer(
        SqlSugarTenantClientFactory clientFactory,
        IOptions<AbpSqlSugarTenantStoreOptions> storeOptions,
        SqlSugarTenantManager manager,
        ITenantNormalizer tenantNormalizer
    )
    {
        _dataAccess = new SqlSugarTenantStoreDataAccess(clientFactory);
        _options = storeOptions.Value;
        _manager = manager;
        _tenantNormalizer = tenantNormalizer;
    }

    /// <summary>
    /// 通过 CodeFirst 确保租户注册表存在（可重复调用）。
    /// </summary>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>表示异步建表检查的 <c>Task</c>。</returns>
    public Task EnsureTableAsync(CancellationToken cancellationToken = default)
    {
        return _dataAccess.EnsureTableAsync(cancellationToken);
    }

    /// <summary>
    /// 将选项 <c>SeedTenants</c> 中的种子租户按 <c>Id</c> 幂等写入租户注册表。
    /// </summary>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>表示异步种子写入的 <c>Task</c>；已存在的 ID 会被跳过。</returns>
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        foreach (var seed in _options.SeedTenants)
        {
            if (seed.Id == System.Guid.Empty)
            {
                continue;
            }

            if (await _dataAccess.FindByIdAsync(seed.Id, cancellationToken) != null)
            {
                continue;
            }

            await _manager.CreateAsync(
                new TenantConfiguration(
                    seed.Id,
                    seed.Name,
                    _tenantNormalizer.NormalizeName(seed.Name) ?? seed.Name,
                    seed.EditionId
                )
                {
                    IsActive = seed.IsActive,
                    ConnectionStrings = seed.ConnectionStrings,
                },
                cancellationToken
            );
        }
    }
}
