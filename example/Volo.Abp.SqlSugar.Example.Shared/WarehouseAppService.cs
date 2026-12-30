using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Volo.Abp.Data;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Linq;
using Volo.Abp.Uow;

namespace Volo.Abp.SqlSugar.Example.Shared;

/// <summary>
/// 共享应用服务：Basic 与 Full 两个 Web 示例都通过它暴露 HTTP 端点。
/// 所有写方法只标 [UnitOfWork]，不做任何显式 Complete，提交由 ABP 拦截器完成。
/// </summary>
public class WarehouseAppService : ITransientDependency, IUnitOfWorkEnabled
{
    private readonly IRepository<Warehouse, Guid> _warehouses;
    private readonly IRepository<StockItem, Guid> _stockItems;
    private readonly IDataFilter _dataFilter;
    private readonly IAsyncQueryableProvider _asyncQueryableProvider;
    private readonly IUnitOfWorkManager _unitOfWorkManager;

    public WarehouseAppService(
        IRepository<Warehouse, Guid> warehouses,
        IRepository<StockItem, Guid> stockItems,
        IDataFilter dataFilter,
        IAsyncQueryableProvider asyncQueryableProvider,
        IUnitOfWorkManager unitOfWorkManager
    )
    {
        _warehouses = warehouses;
        _stockItems = stockItems;
        _dataFilter = dataFilter;
        _asyncQueryableProvider = asyncQueryableProvider;
        _unitOfWorkManager = unitOfWorkManager;
    }

    [UnitOfWork]
    public virtual async Task<Warehouse> CreateWithStockAsync(
        string code,
        string name,
        string sku,
        int quantity
    )
    {
        var warehouse = Warehouse.Create(code, name);
        warehouse.MarkCreatedEvent();

        await _warehouses.InsertAsync(warehouse);
        await _stockItems.InsertAsync(
            new StockItem
            {
                WarehouseId = warehouse.Id,
                Sku = sku,
                Quantity = quantity,
            }
        );

        return warehouse;
    }

    [UnitOfWork]
    public virtual async Task<Warehouse?> FindAsync(Guid id)
    {
        return await _warehouses.FindAsync(id);
    }

    [UnitOfWork]
    public virtual async Task<List<Warehouse>> SearchAsync(
        string? keyword,
        int skip = 0,
        int take = 20
    )
    {
        var queryable = await _warehouses.GetQueryableAsync();
        if (!keyword.IsNullOrWhiteSpace())
        {
            queryable = queryable.Where(w => w.Name.Contains(keyword!));
        }

        return await _asyncQueryableProvider.ToListAsync(
            queryable.OrderBy(w => w.Name).Skip(skip).Take(take)
        );
    }

    [UnitOfWork]
    public virtual async Task<long> CountAsync()
    {
        return await _warehouses.GetCountAsync();
    }

    [UnitOfWork]
    public virtual async Task<Warehouse> RenameAsync(Guid id, string newName)
    {
        var warehouse = await _warehouses.GetAsync(id);
        warehouse.Rename(newName);
        await _warehouses.UpdateAsync(warehouse);
        return warehouse;
    }

    [UnitOfWork]
    public virtual async Task DeleteAsync(Guid id)
    {
        await _warehouses.DeleteAsync(id);
    }

    [UnitOfWork]
    public virtual async Task<List<Warehouse>> GetRecycleBinAsync()
    {
        using (_dataFilter.Disable<ISoftDelete>())
        {
            return await _warehouses.GetListAsync(w => w.IsDeleted);
        }
    }

    [UnitOfWork]
    public virtual async Task CreateThenThrowAsync(string code)
    {
        await _warehouses.InsertAsync(Warehouse.Create(code, "即将回滚的仓库"));
        throw new InvalidOperationException("模拟业务异常：当前请求应整体回滚。");
    }

    /// <summary>
    /// 显式回滚演示：当业务代码必须自己吞掉异常时，ABP 只会按「请求正常结束」提交事务，
    /// 此时必须显式调用 IUnitOfWork.RollbackAsync 才能保证数据不落地。
    /// </summary>
    [UnitOfWork]
    public virtual async Task<long> CreateThenThrowWithExplicitRollbackAsync(string code)
    {
        try
        {
            await _warehouses.InsertAsync(Warehouse.Create(code, "显式回滚演示仓库"));
            throw new InvalidOperationException("模拟业务异常：显式回滚。");
        }
        catch (InvalidOperationException)
        {
            await _unitOfWorkManager.Current!.RollbackAsync();

            // 回滚后旧 SqlSugar 上下文仍可能保留失效的事务/连接关联，不能继续查询。
            // 用独立的非事务工作单元读取数据库中的实际行数，证明插入没有落地。
            using var uow = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: false);
            var count = await _warehouses.GetCountAsync();
            await uow.CompleteAsync();
            return count;
        }
    }

    /// <summary>
    /// 乐观并发演示：同一行被两个 UOW 先后读取，第二次更新应因过期并发戳失败。
    /// </summary>
    public virtual async Task<string> ConcurrencyDemoAsync(Guid id)
    {
        Warehouse first;
        Warehouse second;

        using (var uow = _unitOfWorkManager.Begin(requiresNew: true))
        {
            first = await _warehouses.GetAsync(id);
            await uow.CompleteAsync();
        }

        using (var uow = _unitOfWorkManager.Begin(requiresNew: true))
        {
            second = await _warehouses.GetAsync(id);
            await uow.CompleteAsync();
        }

        using (var uow = _unitOfWorkManager.Begin(requiresNew: true))
        {
            first.Rename("第一次修改（成功）");
            await _warehouses.UpdateAsync(first);
            await uow.CompleteAsync();
        }

        try
        {
            using var uow = _unitOfWorkManager.Begin(requiresNew: true);
            second.Rename("第二次修改（应失败）");
            await _warehouses.UpdateAsync(second);
            await uow.CompleteAsync();
            return "未检测到并发冲突（不符合预期）";
        }
        catch (AbpDbConcurrencyException)
        {
            return "已按预期抛出 AbpDbConcurrencyException：过期并发戳的更新被拒绝。";
        }
    }
}
