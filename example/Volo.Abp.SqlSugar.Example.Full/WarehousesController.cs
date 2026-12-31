using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Volo.Abp.SqlSugar.Example.Shared;

namespace Volo.Abp.SqlSugar.Example.Full;

/// <summary>
/// 仓库完整演示接口：在 CRUD 基础上展示多租户隔离、软删除回收站、并发冲突与事务回滚。
/// </summary>
[ApiController]
[Route("api/warehouses")]
public class WarehousesController : ControllerBase
{
    private readonly WarehouseAppService _service;

    /// <summary>
    /// 初始化仓库完整演示控制器。
    /// </summary>
    /// <param name="service">仓库应用服务，内部通过仓储执行 SQL 并受当前租户上下文影响。</param>
    public WarehousesController(WarehouseAppService service)
    {
        _service = service;
    }

    /// <summary>
    /// 按关键字分页搜索当前租户可见的仓库（自动应用多租户与软删除过滤）。
    /// </summary>
    /// <param name="keyword">可选名称或编码关键字，为空时不过滤。</param>
    /// <param name="skip">跳过的记录数，用于分页偏移。</param>
    /// <param name="take">返回的最大记录数。</param>
    /// <returns>异步任务，完成后返回匹配的仓库列表。</returns>
    [HttpGet]
    public Task<List<Warehouse>> Search(
        [FromQuery] string? keyword,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 20
    )
    {
        return _service.SearchAsync(keyword, skip, take);
    }

    /// <summary>
    /// 获取当前租户下未软删除仓库的总行数。
    /// </summary>
    /// <returns>异步任务，完成后返回仓库总行数。</returns>
    [HttpGet("count")]
    public Task<long> Count()
    {
        return _service.CountAsync();
    }

    /// <summary>
    /// 按主键查询当前租户下可见的单个仓库。
    /// </summary>
    /// <param name="id">仓库主键 GUID。</param>
    /// <returns>异步任务，找到时返回 200 及仓库实体，不存在时返回 404。</returns>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<Warehouse>> Get(Guid id)
    {
        var warehouse = await _service.FindAsync(id);
        return warehouse == null ? NotFound() : Ok(warehouse);
    }

    /// <summary>
    /// 在同一工作单元内创建仓库与库存，并触发本地创建事件，请求成功后自动提交事务。
    /// </summary>
    /// <param name="request">包含编码、名称、SKU 与初始库存数量的创建请求。</param>
    /// <returns>异步任务，完成后返回 201 与新建仓库实体。</returns>
    [HttpPost]
    public async Task<ActionResult<Warehouse>> Create([FromBody] CreateWarehouseRequest request)
    {
        var warehouse = await _service.CreateWithStockAsync(
            request.Code,
            request.Name,
            request.Sku,
            request.Quantity
        );
        return Created($"/api/warehouses/{warehouse.Id}", warehouse);
    }

    /// <summary>
    /// 重命名指定仓库并返回更新后的实体（触发重命名领域/本地事件）。
    /// </summary>
    /// <param name="id">仓库主键 GUID。</param>
    /// <param name="request">包含新名称的重命名请求。</param>
    /// <returns>异步任务，完成后返回更新后的仓库实体。</returns>
    [HttpPut("{id:guid}/rename")]
    public Task<Warehouse> Rename(Guid id, [FromBody] RenameWarehouseRequest request)
    {
        return _service.RenameAsync(id, request.NewName);
    }

    /// <summary>
    /// 软删除指定仓库并触发实体删除事件。
    /// </summary>
    /// <param name="id">仓库主键 GUID。</param>
    /// <returns>异步任务，完成后返回 204 无内容响应。</returns>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        await _service.DeleteAsync(id);
        return NoContent();
    }

    /// <summary>
    /// 查询回收站：临时关闭软删除过滤器，返回当前租户下已软删除的仓库。
    /// </summary>
    /// <returns>异步任务，完成后返回已软删除的仓库列表。</returns>
    [HttpGet("recycle-bin")]
    public Task<List<Warehouse>> RecycleBin()
    {
        return _service.GetRecycleBinAsync();
    }

    /// <summary>
    /// 并发冲突演示：返回文本中包含 AbpDbConcurrencyException 即表示过期并发戳已被拒绝。
    /// </summary>
    /// <param name="id">仓库主键 GUID。</param>
    /// <returns>异步任务，完成后返回并发检查过程的说明文本。</returns>
    [HttpPost("{id:guid}/concurrency-demo")]
    public Task<string> ConcurrencyDemo(Guid id)
    {
        return _service.ConcurrencyDemoAsync(id);
    }

    /// <summary>
    /// 事务自动回滚演示：异常必须冒泡到 ABP，不能在此 Action 内吞掉，否则事务会被提交。
    /// </summary>
    /// <param name="code">用于插入临时仓库的编码。</param>
    /// <returns>正常执行会因异常返回 500 而不会走到返回值，声明类型为 <c>IActionResult</c> 任务。</returns>
    [HttpPost("rollback-demo")]
    public async Task<IActionResult> RollbackDemo([FromBody] string code)
    {
        await _service.CreateThenThrowAsync(code);
        return Ok(new { expected = "不会执行到这里" });
    }

    /// <summary>
    /// 显式回滚演示：服务内部捕获异常后主动回滚工作单元，对比回滚前后的仓库行数。
    /// </summary>
    /// <param name="code">用于插入临时仓库的编码。</param>
    /// <returns>异步任务，完成后返回前后行数及 <c>rolledBack</c> 是否一致。</returns>
    [HttpPost("rollback-demo-explicit")]
    public async Task<IActionResult> RollbackDemoExplicit([FromBody] string code)
    {
        var before = await _service.CountAsync();
        var after = await _service.CreateThenThrowWithExplicitRollbackAsync(code);
        return Ok(
            new
            {
                before,
                after,
                rolledBack = before == after,
            }
        );
    }
}
