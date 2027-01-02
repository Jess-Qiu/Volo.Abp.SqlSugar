using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SqlSugar;

namespace Volo.Abp.SqlSugar.MultiTenancy.Internal;

/// <summary>
/// 针对租户注册表的纯数据访问封装，不包含缓存逻辑。
/// </summary>
internal class SqlSugarTenantStoreDataAccess
{
    private readonly SqlSugarTenantClientFactory _clientFactory;

    public SqlSugarTenantStoreDataAccess(SqlSugarTenantClientFactory clientFactory)
    {
        _clientFactory = clientFactory;
    }

    public async Task EnsureTableAsync(CancellationToken cancellationToken = default)
    {
        using var client = _clientFactory.Create();
        client.CodeFirst.InitTables(typeof(SqlSugarTenantRecord));
        await Task.CompletedTask;
    }

    public async Task<SqlSugarTenantRecord?> FindByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        using var client = _clientFactory.Create();
        var items = await client
            .Queryable<SqlSugarTenantRecord>()
            .Where(x => x.Id == id)
            .Take(1)
            .ToListAsync(cancellationToken);
        return items.FirstOrDefault();
    }

    public async Task<SqlSugarTenantRecord?> FindByNormalizedNameAsync(
        string normalizedName,
        CancellationToken cancellationToken = default
    )
    {
        using var client = _clientFactory.Create();
        var items = await client
            .Queryable<SqlSugarTenantRecord>()
            .Where(x => x.NormalizedName == normalizedName)
            .Take(1)
            .ToListAsync(cancellationToken);
        return items.FirstOrDefault();
    }

    public async Task<List<SqlSugarTenantRecord>> GetListAsync(
        CancellationToken cancellationToken = default
    )
    {
        using var client = _clientFactory.Create();
        return await client.Queryable<SqlSugarTenantRecord>().ToListAsync(cancellationToken);
    }

    public async Task InsertAsync(
        SqlSugarTenantRecord record,
        CancellationToken cancellationToken = default
    )
    {
        using var client = _clientFactory.Create();
        await client.Insertable(record).ExecuteCommandAsync(cancellationToken);
    }

    public async Task<int> UpdateAsync(
        SqlSugarTenantRecord record,
        CancellationToken cancellationToken = default
    )
    {
        using var client = _clientFactory.Create();
        // 整行按主键更新（默认不忽略 null），保证把连接串或版本号清空时能覆盖数据库旧值。
        return await client.Updateable(record).ExecuteCommandAsync(cancellationToken);
    }

    public async Task<int> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        using var client = _clientFactory.Create();
        return await client
            .Deleteable<SqlSugarTenantRecord>()
            .Where(x => x.Id == id)
            .ExecuteCommandAsync(cancellationToken);
    }
}
