using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Volo.Abp;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.MultiTenancy;
using Volo.Abp.SqlSugar.Example.Shared;
using Volo.Abp.SqlSugar.MultiTenancy;
using Volo.Abp.Uow;

namespace Volo.Abp.SqlSugar.Example.TenantStore;

/// <summary>
/// 演示通过 SqlSugar Provider 持久化的租户注册信息 CRUD。
/// </summary>
[ApiController]
[Route("api/tenant-records")]
public class TenantRecordsController : ControllerBase
{
    private readonly SqlSugarTenantManager _manager;

    /// <summary>
    /// 初始化控制器。
    /// </summary>
    /// <param name="manager">租户注册信息管理器。</param>
    public TenantRecordsController(SqlSugarTenantManager manager)
    {
        _manager = manager;
    }

    /// <summary>
    /// 查询全部租户注册记录。
    /// </summary>
    /// <returns>异步任务，完成后返回 200 与租户列表。</returns>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TenantConfiguration>>> GetList()
    {
        return Ok(await _manager.GetListAsync());
    }

    /// <summary>
    /// 按 ID 查询租户注册记录。
    /// </summary>
    /// <param name="id">租户 ID。</param>
    /// <returns>异步任务，完成后返回匹配记录或 404。</returns>
    [HttpGet("{id}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var item = await _manager.GetAsync(id);
        return item == null ? NotFound() : Ok(item);
    }

    /// <summary>
    /// 新增租户注册记录（输入示例包含 Name/IsActive/ConnectionStrings）。
    /// </summary>
    /// <param name="input">租户注册输入。</param>
    /// <returns>异步任务，完成后返回创建结果或 400 错误说明。</returns>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] TenantRecordInput input)
    {
        try
        {
            var created = await _manager.CreateAsync(input.ToConfiguration(input.Id));
            return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
        }
        catch (AbpException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>
    /// 更新租户注册记录（如修改连接串或停用状态），保存后立即失效缓存。
    /// </summary>
    /// <param name="id">要更新的租户 ID。</param>
    /// <param name="input">新的租户注册内容。</param>
    /// <returns>异步任务，完成后返回更新结果或 400 错误说明。</returns>
    [HttpPut("{id}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] TenantRecordInput input)
    {
        try
        {
            return Ok(await _manager.UpdateAsync(id, input.ToConfiguration(id)));
        }
        catch (AbpException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>
    /// 删除租户注册记录（不会删除对应的物理数据库）。
    /// </summary>
    /// <param name="id">要删除的租户 ID。</param>
    /// <returns>异步任务，完成后返回 204。</returns>
    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        await _manager.DeleteAsync(id);
        return NoContent();
    }
}

/// <summary>
/// 演示当前租户上下文、连接串路由与可见仓库数据。
/// </summary>
[ApiController]
[Route("api/tenant-context")]
public class TenantContextController : ControllerBase
{
    private readonly ICurrentTenant _currentTenant;
    private readonly IRepository<Warehouse, Guid> _warehouses;
    private readonly IUnitOfWorkManager _unitOfWorkManager;
    private readonly ITenantStore _tenantStore;

    /// <summary>
    /// 初始化控制器。
    /// </summary>
    /// <param name="currentTenant">当前租户访问器。</param>
    /// <param name="warehouses">仓库仓储。</param>
    /// <param name="unitOfWorkManager">工作单元管理器。</param>
    /// <param name="tenantStore">合并后的多租户配置存储。</param>
    public TenantContextController(
        ICurrentTenant currentTenant,
        IRepository<Warehouse, Guid> warehouses,
        IUnitOfWorkManager unitOfWorkManager,
        ITenantStore tenantStore
    )
    {
        _currentTenant = currentTenant;
        _warehouses = warehouses;
        _unitOfWorkManager = unitOfWorkManager;
        _tenantStore = tenantStore;
    }

    /// <summary>
    /// 返回合并后的生效租户列表（appsettings 打底 + 数据库覆盖），与只查数据库的 /api/tenant-records 对照。
    /// </summary>
    /// <returns>异步任务，完成后返回合并生效的租户列表。</returns>
    [HttpGet("tenants")]
    public async Task<ActionResult<IReadOnlyList<TenantConfiguration>>> GetMergedTenants()
    {
        return Ok(await _tenantStore.GetListAsync());
    }

    /// <summary>
    /// 返回当前租户 ID 与当前上下文可见的仓库列表（用于对比宿主与各租户独立库）。
    /// </summary>
    /// <returns>异步任务，完成后返回当前租户与可见仓库信息。</returns>
    [HttpGet("current")]
    public async Task<IActionResult> GetCurrent()
    {
        // 显式开启只读非事务 UOW，保证不依赖控制器方法拦截器也能获取 DbContext。
        using var uow = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: false);
        var warehouses = await _warehouses.GetListAsync();
        await uow.CompleteAsync();

        return Ok(
            new
            {
                tenantId = _currentTenant.Id,
                tenantName = _currentTenant.Name,
                warehouseCount = warehouses.Count,
                warehouses = warehouses
                    .Select(x => new
                    {
                        x.Id,
                        x.Code,
                        x.Name,
                        x.TenantId,
                    })
                    .ToList(),
            }
        );
    }
}
