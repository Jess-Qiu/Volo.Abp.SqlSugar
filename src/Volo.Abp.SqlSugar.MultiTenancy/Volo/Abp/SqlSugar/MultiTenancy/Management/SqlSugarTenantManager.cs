using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Volo.Abp;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Guids;
using Volo.Abp.MultiTenancy;
using Volo.Abp.SqlSugar.MultiTenancy.Internal;

namespace Volo.Abp.SqlSugar.MultiTenancy;

/// <summary>
/// 提供租户注册表数据库记录的管理 CRUD 操作，并在写入后立即使合并快照缓存失效。
/// </summary>
/// <remarks>
/// 本管理器只读写数据库表，不修改 appsettings。查询优先级由 <see cref="SqlSugarTenantStore"/> 决定（数据库覆盖 appsettings）：
/// 因此新增/更新与 appsettings 同 Id 或同名记录会直接覆盖静态配置；删除数据库覆盖记录后，会回落显示 appsettings 中的原配置。
/// 每个方法只执行单行 SQL 或一次独立读取，不要求外层已开启 UOW；删除注册记录不会删除租户物理数据库。
/// </remarks>
public class SqlSugarTenantManager : ITransientDependency
{
    private readonly SqlSugarTenantStoreDataAccess _dataAccess;
    private readonly ITenantNormalizer _tenantNormalizer;
    private readonly IGuidGenerator _guidGenerator;
    private readonly SqlSugarTenantStoreCache _cache;

    /// <summary>
    /// 初始化 <see cref="SqlSugarTenantManager"/> 类的新实例。
    /// </summary>
    /// <param name="clientFactory">租户注册表专用 SqlSugar 客户端工厂。</param>
    /// <param name="tenantNormalizer">ABP 租户名规范化器。</param>
    /// <param name="guidGenerator">ABP GUID 生成器。</param>
    /// <param name="cache">合并快照缓存，用于写入后整体失效。</param>
    public SqlSugarTenantManager(
        SqlSugarTenantClientFactory clientFactory,
        ITenantNormalizer tenantNormalizer,
        IGuidGenerator guidGenerator,
        SqlSugarTenantStoreCache cache
    )
    {
        _dataAccess = new SqlSugarTenantStoreDataAccess(clientFactory);
        _tenantNormalizer = tenantNormalizer;
        _guidGenerator = guidGenerator;
        _cache = cache;
    }

    /// <summary>
    /// 从数据库表读取单个租户的最新配置（只查数据库来源，不含 appsettings 来源）。
    /// </summary>
    /// <param name="id">租户 ID。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回数据库中的租户配置；数据库无该记录时返回 <c>null</c>。</returns>
    public async Task<TenantConfiguration?> GetAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var record = await _dataAccess.FindByIdAsync(id, cancellationToken);
        return record == null ? null : SqlSugarTenantMapper.ToConfiguration(record);
    }

    /// <summary>
    /// 从数据库表读取全部租户的最新配置（只查数据库来源，不含 appsettings 来源）。
    /// </summary>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回数据库中的租户配置列表；无记录时为空列表。</returns>
    public async Task<IReadOnlyList<TenantConfiguration>> GetListAsync(
        CancellationToken cancellationToken = default
    )
    {
        var records = await _dataAccess.GetListAsync(cancellationToken);
        var configurations = new List<TenantConfiguration>(records.Count);
        foreach (var record in records)
        {
            configurations.Add(SqlSugarTenantMapper.ToConfiguration(record));
        }

        return configurations;
    }

    /// <summary>
    /// 在数据库表中创建一条租户注册记录并失效合并缓存。
    /// </summary>
    /// <param name="input">租户配置输入；<c>Id</c> 为 <see cref="Guid.Empty"/> 时自动生成新 GUID。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回已创建的租户配置。</returns>
    /// <exception cref="AbpException">名称为空、数据库中规范化名称重复或指定 ID 在数据库中已存在时抛出。</exception>
    /// <remarks>数据库与 appsettings 存在同 Id/同名记录时不冲突，写入成功后运行时查询将以本条数据库记录为准。</remarks>
    public async Task<TenantConfiguration> CreateAsync(
        TenantConfiguration input,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(input);
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            throw new AbpException("Tenant name cannot be null or empty.");
        }

        var id = input.Id == Guid.Empty ? _guidGenerator.Create() : input.Id;
        var normalizedName = NormalizeRequired(input.NormalizedName, input.Name);

        if (await _dataAccess.FindByIdAsync(id, cancellationToken) != null)
        {
            throw new AbpException($"Tenant '{id}' already exists.");
        }

        if (await _dataAccess.FindByNormalizedNameAsync(normalizedName, cancellationToken) != null)
        {
            throw new AbpException($"Normalized tenant name '{normalizedName}' already exists.");
        }

        var record = SqlSugarTenantMapper.ToRecord(
            new TenantConfiguration(id, input.Name, normalizedName, input.EditionId)
            {
                IsActive = input.IsActive,
                ConnectionStrings = input.ConnectionStrings,
            },
            normalizedName
        );
        await _dataAccess.InsertAsync(record, cancellationToken);

        _cache.Invalidate();
        return SqlSugarTenantMapper.ToConfiguration(record);
    }

    /// <summary>
    /// 更新数据库表中指定 ID 的租户注册记录并失效合并缓存。
    /// </summary>
    /// <param name="id">要更新的租户 ID。</param>
    /// <param name="input">新的租户配置内容。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>异步任务，完成后返回更新后的租户配置。</returns>
    /// <exception cref="AbpException">数据库目标记录不存在、名称为空或新规范化名称与其他数据库租户重复时抛出。</exception>
    public async Task<TenantConfiguration> UpdateAsync(
        Guid id,
        TenantConfiguration input,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(input);
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            throw new AbpException("Tenant name cannot be null or empty.");
        }

        var existing = await _dataAccess.FindByIdAsync(id, cancellationToken);
        if (existing == null)
        {
            throw new AbpException($"Tenant '{id}' was not found.");
        }

        var normalizedName = NormalizeRequired(input.NormalizedName, input.Name);
        if (normalizedName != existing.NormalizedName)
        {
            var duplicate = await _dataAccess.FindByNormalizedNameAsync(
                normalizedName,
                cancellationToken
            );
            if (duplicate != null && duplicate.Id != id)
            {
                throw new AbpException(
                    $"Normalized tenant name '{normalizedName}' already exists."
                );
            }
        }

        existing.Name = input.Name;
        existing.NormalizedName = normalizedName;
        existing.IsActive = input.IsActive;
        existing.EditionId = input.EditionId;
        existing.ConnectionStringsJson = SqlSugarTenantMapper
            .ToRecord(input, normalizedName)
            .ConnectionStringsJson;

        await _dataAccess.UpdateAsync(existing, cancellationToken);

        _cache.Invalidate();
        return SqlSugarTenantMapper.ToConfiguration(existing);
    }

    /// <summary>
    /// 删除数据库表中指定 ID 的租户注册记录（物理删除该行，不删除租户数据库文件或实例）。
    /// </summary>
    /// <param name="id">要删除的租户 ID。</param>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>表示异步删除操作的 <c>Task</c>；数据库记录不存在时幂等返回。</returns>
    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var existing = await _dataAccess.FindByIdAsync(id, cancellationToken);
        if (existing != null)
        {
            await _dataAccess.DeleteAsync(id, cancellationToken);
        }

        _cache.Invalidate();
    }

    private string NormalizeRequired(string? normalizedName, string name)
    {
        var candidate = string.IsNullOrWhiteSpace(normalizedName) ? name : normalizedName;
        return _tenantNormalizer.NormalizeName(candidate) ?? candidate.ToUpperInvariant();
    }
}
