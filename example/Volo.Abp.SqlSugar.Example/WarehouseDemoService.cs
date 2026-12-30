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

namespace Volo.Abp.SqlSugar.Example;

/// <summary>
/// 示例应用服务。注意：
/// 1. 方法标记 [UnitOfWork] 且为 virtual，ABP 才会通过动态代理开启工作单元；
/// 2. 类实现 IUnitOfWorkEnabled，确保 UOW 拦截器注册；
/// 3. 方法体内与普通 ABP + EF Core 应用服务写法完全一致。
/// </summary>
public class WarehouseDemoService : ITransientDependency, IUnitOfWorkEnabled
{
    private readonly IRepository<Warehouse, Guid> _warehouseRepository;
    private readonly IRepository<StockItem, Guid> _stockItemRepository;
    private readonly IDataFilter _dataFilter;
    private readonly IAsyncQueryableProvider _asyncQueryableProvider;
    private readonly IUnitOfWorkManager _unitOfWorkManager;

    public WarehouseDemoService(
        IRepository<Warehouse, Guid> warehouseRepository,
        IRepository<StockItem, Guid> stockItemRepository,
        IDataFilter dataFilter,
        IAsyncQueryableProvider asyncQueryableProvider,
        IUnitOfWorkManager unitOfWorkManager
    )
    {
        _warehouseRepository = warehouseRepository;
        _stockItemRepository = stockItemRepository;
        _dataFilter = dataFilter;
        _asyncQueryableProvider = asyncQueryableProvider;
        _unitOfWorkManager = unitOfWorkManager;
    }

    /// <summary>同一 UOW 内写两张表：任一失败整体回滚。</summary>
    [UnitOfWork]
    public virtual async Task<Warehouse> CreateWarehouseWithStockAsync(
        string code,
        string name,
        string sku,
        int quantity
    )
    {
        var warehouse = Warehouse.Create(code, name);

        // TenantId 已在 Warehouse 构造函数中通过 EntityHelper.TrySetTenantId 按当前租户写入。
        warehouse.MarkCreatedEvent();

        await _warehouseRepository.InsertAsync(warehouse);
        await _stockItemRepository.InsertAsync(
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
    public virtual async Task<Warehouse> RenameAsync(Guid id, string newName)
    {
        var warehouse = await _warehouseRepository.GetAsync(id);
        warehouse.Rename(newName);
        await _warehouseRepository.UpdateAsync(warehouse);
        return warehouse;
    }

    /// <summary>软删除：行仍在数据库中，但默认查询不可见。</summary>
    [UnitOfWork]
    public virtual async Task DeleteAsync(Guid id)
    {
        await _warehouseRepository.DeleteAsync(id);
    }

    /// <summary>演示 LINQ 白名单 + 异步执行（IAsyncQueryableProvider）。</summary>
    [UnitOfWork]
    public virtual async Task<List<string>> SearchNamesAsync(string keyword)
    {
        var queryable = await _warehouseRepository.GetQueryableAsync();
        var query = queryable
            .Where(w => w.Name.Contains(keyword))
            .OrderBy(w => w.Name)
            .Select(w => w.Name);

        return await _asyncQueryableProvider.ToListAsync(query);
    }

    [UnitOfWork]
    public virtual async Task<int> CountAsync()
    {
        return (int)await _warehouseRepository.GetCountAsync();
    }

    /// <summary>回收站：临时关闭软删除过滤器。</summary>
    [UnitOfWork]
    public virtual async Task<List<Warehouse>> GetRecycleBinAsync()
    {
        using (_dataFilter.Disable<ISoftDelete>())
        {
            return await _warehouseRepository.GetListAsync(w => w.IsDeleted);
        }
    }

    /// <summary>演示 UOW 回滚：插入后抛异常，数据库不应有任何变化。</summary>
    [UnitOfWork]
    public virtual async Task CreateThenThrowAsync(string code)
    {
        var warehouse = Warehouse.Create(code, "即将回滚的仓库");
        await _warehouseRepository.InsertAsync(warehouse);

        throw new InvalidOperationException("模拟业务异常，整个工作单元应当回滚。");
    }

    /// <summary>
    /// 演示乐观并发：两个独立 UOW 各读取一次同一行，先后更新，
    /// 第二个更新携带过期并发戳，应抛出 AbpDbConcurrencyException。
    /// </summary>
    public virtual async Task<string> DemonstrateConcurrencyConflictAsync(Guid id)
    {
        Warehouse first;
        Warehouse second;

        using (var uow = _unitOfWorkManager.Begin(requiresNew: true))
        {
            first = await _warehouseRepository.GetAsync(id);
            await uow.CompleteAsync();
        }

        using (var uow = _unitOfWorkManager.Begin(requiresNew: true))
        {
            second = await _warehouseRepository.GetAsync(id);
            await uow.CompleteAsync();
        }

        using (var uow = _unitOfWorkManager.Begin(requiresNew: true))
        {
            first.Rename("第一次修改（成功）");
            await _warehouseRepository.UpdateAsync(first);
            await uow.CompleteAsync();
        }

        try
        {
            using var uow = _unitOfWorkManager.Begin(requiresNew: true);
            second.Rename("第二次修改（应失败）");
            await _warehouseRepository.UpdateAsync(second);
            await uow.CompleteAsync();
            return "未检测到并发冲突（不符合预期）";
        }
        catch (AbpDbConcurrencyException)
        {
            return "已按预期抛出 AbpDbConcurrencyException，过期数据未覆盖第一次修改。";
        }
    }
}
