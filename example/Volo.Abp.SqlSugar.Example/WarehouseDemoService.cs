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
/// 1. 方法标记 [UnitOfWork] 且为 public virtual，ABP 才会通过动态代理开启工作单元；
/// 2. 类实现 IUnitOfWorkEnabled，确保 UOW 拦截器注册；
/// 3. 方法体内与普通 ABP + EF Core 应用服务写法完全一致。
/// </summary>
/// <remarks>
/// 生效前提：类实现 <see cref="IUnitOfWorkEnabled"/> 并注册为可拦截的 DI 服务（此处通过 <c>ITransientDependency</c> 自动注册），
/// 调用方必须从 DI 容器解析本服务以获得 Autofac 动态代理（不能自行 new 实例），且目标方法为带 <c>[UnitOfWork]</c> 的 public virtual 方法。
/// SqlSugar 仓储的写操作立即执行 SQL 并加入当前 UOW 事务，不依赖 ChangeTracker 或 SaveChanges；事务提交/回滚与事件发布统一由 UOW 控制。
/// </remarks>
public class WarehouseDemoService : ITransientDependency, IUnitOfWorkEnabled
{
    private readonly IRepository<Warehouse, Guid> _warehouseRepository;
    private readonly IRepository<StockItem, Guid> _stockItemRepository;
    private readonly IDataFilter _dataFilter;
    private readonly IAsyncQueryableProvider _asyncQueryableProvider;
    private readonly IUnitOfWorkManager _unitOfWorkManager;

    /// <summary>
    /// 初始化示例应用服务并注入仓储、数据过滤器与 UOW 管理器。
    /// </summary>
    /// <param name="warehouseRepository">仓库聚合根的默认仓储。</param>
    /// <param name="stockItemRepository">库存条目的默认仓储。</param>
    /// <param name="dataFilter">用于临时启停软删除等数据过滤器的 ABP 服务。</param>
    /// <param name="asyncQueryableProvider">在白名单 IQueryable 上执行异步查询的 ABP 提供程序。</param>
    /// <param name="unitOfWorkManager">用于手动开启独立工作单元的管理器。</param>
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

    /// <summary>
    /// 同一 UOW 内写两张表：任一失败整体回滚。
    /// </summary>
    /// <param name="code">仓库业务编码。</param>
    /// <param name="name">仓库名称。</param>
    /// <param name="sku">库存条目的 SKU 编码。</param>
    /// <param name="quantity">初始库存数量。</param>
    /// <returns>异步任务，完成后返回已写入且补齐主键与审计字段的仓库实体。</returns>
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
        // 手动登记自定义创建领域事件；InsertAsync 会将其收集到当前 UOW，等事务提交后才发布。
        warehouse.MarkCreatedEvent();

        // 写操作立即执行 INSERT SQL，但事务归属外层 UOW；StockItem 插入失败同样会回滚已插入的 Warehouse。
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

    /// <summary>
    /// 在事务内读取并重命名仓库，演示修改审计、EntityVersion 与并发戳自动维护。
    /// </summary>
    /// <param name="id">要修改的仓库主键。</param>
    /// <param name="newName">新的仓库名称。</param>
    /// <returns>异步任务，完成后返回已更新且并发戳已刷新的仓库实体。</returns>
    /// <exception cref="AbpException">实体不存在、已被软删除或被租户过滤器排除时抛出 <c>EntityNotFoundException</c>。</exception>
    [UnitOfWork]
    public virtual async Task<Warehouse> RenameAsync(Guid id, string newName)
    {
        // GetAsync 查询时会应用软删除与多租户过滤，并在当前 UOW 中记录原始并发戳快照。
        var warehouse = await _warehouseRepository.GetAsync(id);
        warehouse.Rename(newName);
        // UpdateAsync 自动递增 EntityVersion、写入修改审计字段并刷新 ConcurrencyStamp；旧并发戳随 WHERE 提交以校验并发。
        await _warehouseRepository.UpdateAsync(warehouse);
        return warehouse;
    }

    /// <summary>
    /// 软删除：行仍在数据库中，但默认查询不可见。
    /// </summary>
    /// <param name="id">要软删除的仓库主键。</param>
    /// <returns>表示异步删除操作的 <c>Task</c>。</returns>
    /// <remarks>因实体实现 <see cref="ISoftDelete"/>，仓储将 DELETE 转换为更新 IsDeleted、DeletionTime 等字段，并在提交时发布删除事件。</remarks>
    [UnitOfWork]
    public virtual async Task DeleteAsync(Guid id)
    {
        await _warehouseRepository.DeleteAsync(id);
    }

    /// <summary>
    /// 演示 LINQ 白名单 + 异步执行（IAsyncQueryableProvider）。
    /// </summary>
    /// <param name="keyword">仓库名称包含的关键字。</param>
    /// <returns>异步任务，完成后按名称排序返回匹配仓库的名称列表；无匹配时返回空列表。</returns>
    /// <exception cref="NotSupportedException">查询包含白名单之外的 LINQ 操作或无法翻译的成员访问时抛出。</exception>
    [UnitOfWork]
    public virtual async Task<List<string>> SearchNamesAsync(string keyword)
    {
        // GetQueryableAsync 返回已拼接软删除与多租户条件的白名单 IQueryable，而非直接暴露 SqlSugar 原生查询。
        var queryable = await _warehouseRepository.GetQueryableAsync();
        var query = queryable
            .Where(w => w.Name.Contains(keyword))
            .OrderBy(w => w.Name)
            .Select(w => w.Name);

        // 通过 ABP 异步提供程序执行查询，白名单表达式由适配层安全翻译成 SQL；不可直接对查询调用未适配的异步扩展。
        return await _asyncQueryableProvider.ToListAsync(query);
    }

    /// <summary>
    /// 统计当前租户上下文下未软删除的仓库数量。
    /// </summary>
    /// <returns>异步任务，完成后返回当前过滤条件下的仓库记录数。</returns>
    [UnitOfWork]
    public virtual async Task<int> CountAsync()
    {
        return (int)await _warehouseRepository.GetCountAsync();
    }

    /// <summary>
    /// 回收站：临时关闭软删除过滤器。
    /// </summary>
    /// <returns>异步任务，完成后返回当前租户下已被软删除的仓库列表。</returns>
    /// <remarks>
    /// 原理：仓库查询构建处显式检查 <c>IDataFilter.IsEnabled&lt;ISoftDelete&gt;()</c>（而非 SqlSugar 全局 QueryFilter）。
    /// 调用 <c>Disable&lt;ISoftDelete&gt;()</c> 后，当前异步调用上下文内的软删除过滤器被关闭，查询不再自动附加 IsDeleted == false 条件。
    /// using 结束释放返回的作用域对象时，会恢复进入 using 之前的过滤器启用状态；多租户过滤不受此操作影响。
    /// </remarks>
    [UnitOfWork]
    public virtual async Task<List<Warehouse>> GetRecycleBinAsync()
    {
        using (_dataFilter.Disable<ISoftDelete>())
        {
            // 软删除过滤已关闭，显式筛选 w.IsDeleted 以只取回收站中的数据，避免混入正常数据。
            return await _warehouseRepository.GetListAsync(w => w.IsDeleted);
        }
    }

    /// <summary>
    /// 演示 UOW 回滚：插入后抛异常，数据库不应有任何变化。
    /// </summary>
    /// <param name="code">用于标识回滚测试数据的仓库业务编码。</param>
    /// <returns>表示异步操作的 <c>Task</c>；正常执行路径在抛异常前结束，调用方收到的是已回滚后的异常。</returns>
    /// <exception cref="InvalidOperationException">插入完成后手动抛出，用于模拟业务失败。</exception>
    /// <remarks>异常逃出代理方法边界时，UOW 拦截器会回滚当前事务并丢弃暂存的领域事件，然后才由外部调用方的 catch 捕获。</remarks>
    [UnitOfWork]
    public virtual async Task CreateThenThrowAsync(string code)
    {
        var warehouse = Warehouse.Create(code, "即将回滚的仓库");
        // INSERT SQL 已在当前 UOW 事务中立即执行，但尚未提交，因此随后的异常回滚能够将其撤销。
        await _warehouseRepository.InsertAsync(warehouse);

        // 手动制造业务异常：只要不在这里捕获，异常传播给 [UnitOfWork] 拦截器即触发整个工作单元回滚。
        throw new InvalidOperationException("模拟业务异常，整个工作单元应当回滚。");
    }

    /// <summary>
    /// 演示乐观并发：两个独立 UOW 各读取一次同一行，先后更新，
    /// 第二个更新携带过期并发戳，应抛出 AbpDbConcurrencyException。
    /// </summary>
    /// <param name="id">作为并发冲突演示目标的仓库主键。</param>
    /// <returns>异步任务，完成后返回描述第二次更新是否按预期触发并发冲突的文本。</returns>
    /// <remarks>
    /// 本方法有意不加 <c>[UnitOfWork]</c>，改为通过 <c>IUnitOfWorkManager.Begin(requiresNew: true)</c> 手动控制四段独立工作单元，
    /// 避免外层 UOW 的并发戳快照或仓储缓存干扰两次读取。由于读取 UOW 已结束，更新时回退使用实体实例上保存的旧 ConcurrencyStamp 作为比较基准。
    /// </remarks>
    public virtual async Task<string> DemonstrateConcurrencyConflictAsync(Guid id)
    {
        Warehouse first;
        Warehouse second;

        // 第一次独立 UOW：模拟客户端甲读取当前数据库版本（两个实例此时持有相同的初始 ConcurrencyStamp）。
        using (var uow = _unitOfWorkManager.Begin(requiresNew: true))
        {
            first = await _warehouseRepository.GetAsync(id);
            await uow.CompleteAsync();
        }

        // 第二次独立 UOW：模拟客户端乙在甲提交修改前读取同一行，获得相同版本的另一个实体实例。
        using (var uow = _unitOfWorkManager.Begin(requiresNew: true))
        {
            second = await _warehouseRepository.GetAsync(id);
            await uow.CompleteAsync();
        }

        // 第三次独立 UOW：客户端甲先提交更新，仓储刷新数据库行的 ConcurrencyStamp（并递增 EntityVersion）。
        using (var uow = _unitOfWorkManager.Begin(requiresNew: true))
        {
            first.Rename("第一次修改（成功）");
            await _warehouseRepository.UpdateAsync(first);
            await uow.CompleteAsync();
        }

        try
        {
            // 第四次独立 UOW：客户端乙仍用旧 ConcurrencyStamp 作为 WHERE 条件更新，数据库中该行并发戳已变，影响行数为 0。
            using var uow = _unitOfWorkManager.Begin(requiresNew: true);
            second.Rename("第二次修改（应失败）");
            await _warehouseRepository.UpdateAsync(second);
            await uow.CompleteAsync();
            return "未检测到并发冲突（不符合预期）";
        }
        catch (AbpDbConcurrencyException)
        {
            // 并发异常导致第四个 UOW 回滚，过期实体不会覆盖第一次已提交的修改。
            return "已按预期抛出 AbpDbConcurrencyException，过期数据未覆盖第一次修改。";
        }
    }
}
