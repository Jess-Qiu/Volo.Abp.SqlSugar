using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Volo.Abp.SqlSugar.Example.Shared;

namespace Volo.Abp.SqlSugar.Example.Basic;

/// <summary>
/// 仓库基础演示接口：调用应用服务展示 SqlSugar 仓储查询、自动提交工作单元与软删除回收站。
/// </summary>
[ApiController]
[Route("api/warehouses")]
public class WarehousesController : ControllerBase
{
    private readonly WarehouseAppService _service;

    /// <summary>
    /// 初始化仓库基础演示控制器。
    /// </summary>
    /// <param name="service">仓库应用服务，内部封装仓储调用与工作单元边界。</param>
    public WarehousesController(WarehouseAppService service)
    {
        _service = service;
    }

    /// <summary>
    /// 分页搜索仓库（LINQ 白名单查询：Where/OrderBy/Skip/Take 加异步执行）。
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
    /// 获取未软删除仓库的总行数。
    /// </summary>
    /// <returns>异步任务，完成后返回仓库总行数。</returns>
    [HttpGet("count")]
    public Task<long> Count()
    {
        return _service.CountAsync();
    }

    /// <summary>
    /// 按主键查询单个仓库详情。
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
    /// 创建仓库与库存（同一工作单元）。服务端没有调用任何 Complete：
    /// 请求正常结束即由 ABP 自动提交事务，响应中的实体带有 Id/审计字段/并发戳。
    /// </summary>
    /// <param name="request">包含编码、名称、SKU 与初始库存数量的创建请求。</param>
    /// <returns>异步任务，完成后返回 201 与新建仓库信息（含 <c>Location</c> 头）。</returns>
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
    /// 重命名指定仓库并返回更新后的实体。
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
    /// 软删除指定仓库（行仍保留在数据库中，默认查询不再可见）。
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
    /// 查询回收站：关闭软删除过滤器后仅返回已标记删除的仓库。
    /// </summary>
    /// <returns>异步任务，完成后返回已软删除的仓库列表。</returns>
    [HttpGet("recycle-bin")]
    public Task<List<Warehouse>> RecycleBin()
    {
        return _service.GetRecycleBinAsync();
    }

    /// <summary>
    /// 回滚演示（异常冒泡）：插入后抛异常，由 ABP 返回 500；
    /// 异常冒泡到请求管道，ABP 不会提交事务。请随后调用 GET /api/warehouses/count 验证行数未增加。
    /// 注意：不要在本 Action 内 try/catch，否则请求被视为成功，ABP 会正常提交。
    /// </summary>
    /// <param name="code">用于插入临时仓库的编码。</param>
    /// <returns>正常情况不会返回（异常先冒泡），理论返回类型为 <c>IActionResult</c>。</returns>
    [HttpPost("rollback-demo")]
    public async Task<IActionResult> RollbackDemo([FromBody] string code)
    {
        await _service.CreateThenThrowAsync(code);
        return Ok(new { expected = "不会执行到这里" });
    }

    /// <summary>
    /// 显式回滚演示（业务代码自行吞掉异常的场景）：
    /// 服务内部 catch 后调用 IUnitOfWork.RollbackAsync，返回插入前的行数，前后应一致。
    /// </summary>
    /// <param name="code">用于插入临时仓库的编码。</param>
    /// <returns>异步任务，完成后返回操作前后的行数对比及 <c>rolledBack</c> 是否一致。</returns>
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
