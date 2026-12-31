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
/// <remarks>
/// UOW 拦截生效条件：类实现 <c>IUnitOfWorkEnabled</c>（或继承已具备该约定的 <c>ApplicationService</c> 基类），且被拦截方法为 <c>public virtual</c>。
/// SqlSugar 写操作会立即执行 SQL，事务一致性完全由当前 UOW 的提交/回滚保证；查询由仓储过滤器自动拼接软删除与多租户条件。
/// </remarks>
public class WarehouseAppService : ITransientDependency, IUnitOfWorkEnabled
{
    private readonly IRepository<Warehouse, Guid> _warehouses;
    private readonly IRepository<StockItem, Guid> _stockItems;
    private readonly IDataFilter _dataFilter;
    private readonly IAsyncQueryableProvider _asyncQueryableProvider;
    private readonly IUnitOfWorkManager _unitOfWorkManager;

    /// <summary>
    /// 初始化共享应用服务并注入仓储、数据过滤器与 UOW 管理器。
    /// </summary>
    /// <param name="warehouses">仓库聚合根仓储。</param>
    /// <param name="stockItems">库存项仓储。</param>
    /// <param name="dataFilter">ABP 数据过滤器，用于按作用域临时关闭软删除过滤。</param>
    /// <param name="asyncQueryableProvider">ABP 异步查询提供器，将 LINQ 查询异步翻译为 SqlSugar 查询执行。</param>
    /// <param name="unitOfWorkManager">工作单元管理器，用于手动开启独立 UOW 或显式回滚。</param>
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

    /// <summary>
    /// 在同一工作单元内创建仓库与初始库存项，并登记仓库创建领域事件。
    /// </summary>
    /// <param name="code">仓库编码。</param>
    /// <param name="name">仓库名称。</param>
    /// <param name="sku">初始库存的 SKU 编码。</param>
    /// <param name="quantity">初始库存数量。</param>
    /// <returns>异步任务，完成后返回已插入的 <see cref="Warehouse"/> 实体。</returns>
    [UnitOfWork]
    public virtual async Task<Warehouse> CreateWithStockAsync(
        string code,
        string name,
        string sku,
        int quantity
    )
    {
        // 构造函数内已按当前 ICurrentTenant 设置 TenantId；切换租户后新建的数据会自动归属对应租户。
        var warehouse = Warehouse.Create(code, name);
        warehouse.MarkCreatedEvent();

        // 两次 Insert 立即执行 SQL 但共用当前 UOW 事务；任一失败都会使两张表一起回滚。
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

    /// <summary>
    /// 按主键查询仓库（自动应用软删除与当前租户过滤）。
    /// </summary>
    /// <param name="id">仓库主键 ID。</param>
    /// <returns>异步任务，完成后返回匹配的仓库实体；不存在、已软删除或不属于当前租户时返回 <c>null</c>。</returns>
    [UnitOfWork]
    public virtual async Task<Warehouse?> FindAsync(Guid id)
    {
        return await _warehouses.FindAsync(id);
    }

    /// <summary>
    /// 按名称关键字模糊搜索仓库，并按名称排序分页返回。
    /// </summary>
    /// <param name="keyword">名称匹配关键字；为 <c>null</c> 或空白时不追加名称过滤条件。</param>
    /// <param name="skip">分页跳过的记录数。</param>
    /// <param name="take">分页获取的最大记录数。</param>
    /// <returns>异步任务，完成后返回当前页仓库列表；无匹配时返回空列表。</returns>
    [UnitOfWork]
    public virtual async Task<List<Warehouse>> SearchAsync(
        string? keyword,
        int skip = 0,
        int take = 20
    )
    {
        // GetQueryableAsync 已拼接软删除与租户过滤条件；此处只叠加业务 Where/OrderBy/Skip/Take（均在查询白名单内）。
        var queryable = await _warehouses.GetQueryableAsync();
        if (!keyword.IsNullOrWhiteSpace())
        {
            queryable = queryable.Where(w => w.Name.Contains(keyword!));
        }

        // 通过 IAsyncQueryableProvider 执行异步查询，底层调用 SqlSugar 异步执行而非同步阻塞。
        return await _asyncQueryableProvider.ToListAsync(
            queryable.OrderBy(w => w.Name).Skip(skip).Take(take)
        );
    }

    /// <summary>
    /// 获取当前上下文可见（未软删除且属于当前租户/宿主范围）的仓库总数。
    /// </summary>
    /// <returns>异步任务，完成后返回仓库总数。</returns>
    [UnitOfWork]
    public virtual async Task<long> CountAsync()
    {
        return await _warehouses.GetCountAsync();
    }

    /// <summary>
    /// 重命名指定仓库并更新到数据库（同时触发并发戳刷新、修改审计与实体版本递增）。
    /// </summary>
    /// <param name="id">仓库主键 ID。</param>
    /// <param name="newName">新的仓库名称。</param>
    /// <returns>异步任务，完成后返回已更新的 <see cref="Warehouse"/> 实体。</returns>
    [UnitOfWork]
    public virtual async Task<Warehouse> RenameAsync(Guid id, string newName)
    {
        var warehouse = await _warehouses.GetAsync(id);
        warehouse.Rename(newName);
        // 仓储 UpdateAsync 按原并发戳拼接 UPDATE 条件并立即执行，受影响行数为 0 时抛出并发异常。
        await _warehouses.UpdateAsync(warehouse);
        return warehouse;
    }

    /// <summary>
    /// 软删除指定仓库（写入删除标记与删除审计字段，不物理移除数据行）。
    /// </summary>
    /// <param name="id">要删除的仓库主键 ID。</param>
    /// <returns>表示异步删除操作的 <c>Task</c>。</returns>
    [UnitOfWork]
    public virtual async Task DeleteAsync(Guid id)
    {
        await _warehouses.DeleteAsync(id);
    }

    /// <summary>
    /// 查询回收站：临时关闭软删除过滤器，读取当前租户下已软删除的仓库。
    /// </summary>
    /// <returns>异步任务，完成后返回所有 <c>IsDeleted</c> 为 <c>true</c> 的仓库列表。</returns>
    [UnitOfWork]
    public virtual async Task<List<Warehouse>> GetRecycleBinAsync()
    {
        // using 作用域结束时自动恢复 ISoftDelete 过滤器，后续查询重新只返回未删除数据。
        using (_dataFilter.Disable<ISoftDelete>())
        {
            return await _warehouses.GetListAsync(w => w.IsDeleted);
        }
    }

    /// <summary>
    /// 回滚演示：插入仓库后故意抛出未捕获异常，由 ABP UOW 拦截器自动回滚整个事务。
    /// </summary>
    /// <param name="code">仓库编码。</param>
    /// <returns>表示异步操作的 <c>Task</c>（方法固定抛出异常，不会正常完成）。</returns>
    /// <exception cref="InvalidOperationException">模拟业务异常，触发当前工作单元回滚。</exception>
    [UnitOfWork]
    public virtual async Task CreateThenThrowAsync(string code)
    {
        // 插入 SQL 虽已执行但尚未提交，异常向外抛出后拦截器回滚事务，数据不会落库。
        await _warehouses.InsertAsync(Warehouse.Create(code, "即将回滚的仓库"));
        throw new InvalidOperationException("模拟业务异常：当前请求应整体回滚。");
    }

    /// <summary>
    /// 显式回滚演示：当业务代码必须自己吞掉异常时，ABP 只会按「请求正常结束」提交事务，
    /// 此时必须显式调用 IUnitOfWork.RollbackAsync 才能保证数据不落地。
    /// </summary>
    /// <param name="code">仓库编码。</param>
    /// <returns>异步任务，完成后返回回滚后数据库中实际的仓库总数（用于验证插入未落地）。</returns>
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
    /// <param name="id">参与并发演示的仓库主键 ID。</param>
    /// <returns>异步任务，完成后返回描述并发冲突是否按预期触发的说明文本。</returns>
    /// <remarks>
    /// 本方法不标 <c>[UnitOfWork]</c>，而是手动开启多个 <c>requiresNew: true</c> 的独立 UOW，模拟两个互不知情的请求先后读写同一行。
    /// </remarks>
    public virtual async Task<string> ConcurrencyDemoAsync(Guid id)
    {
        Warehouse first;
        Warehouse second;

        // 1. 在第一个独立 UOW 中读取 first 并结束作用域；first 记住当前的原始并发戳。
        using (var uow = _unitOfWorkManager.Begin(requiresNew: true))
        {
            first = await _warehouses.GetAsync(id);
            await uow.CompleteAsync();
        }

        // 2. 在第二个独立 UOW 中再次读取同一行得到 second，此时两份快照的并发戳相同。
        using (var uow = _unitOfWorkManager.Begin(requiresNew: true))
        {
            second = await _warehouses.GetAsync(id);
            await uow.CompleteAsync();
        }

        // 3. first 先执行更新：UPDATE 按旧并发戳匹配成功并生成新并发戳，随后提交事务。
        using (var uow = _unitOfWorkManager.Begin(requiresNew: true))
        {
            first.Rename("第一次修改（成功）");
            await _warehouses.UpdateAsync(first);
            await uow.CompleteAsync();
        }

        // 4. second 仍携带旧并发戳，UPDATE 条件匹配不到任何行，仓储抛出 AbpDbConcurrencyException。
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
