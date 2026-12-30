using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Volo.Abp.SqlSugar.Example.Shared;

namespace Volo.Abp.SqlSugar.Example.Basic;

[ApiController]
[Route("api/warehouses")]
public class WarehousesController : ControllerBase
{
    private readonly WarehouseAppService _service;

    public WarehousesController(WarehouseAppService service)
    {
        _service = service;
    }

    /// <summary>LINQ 白名单查询（Where/OrderBy/Skip/Take + 异步）。</summary>
    [HttpGet]
    public Task<List<Warehouse>> Search(
        [FromQuery] string? keyword,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 20
    )
    {
        return _service.SearchAsync(keyword, skip, take);
    }

    [HttpGet("count")]
    public Task<long> Count()
    {
        return _service.CountAsync();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<Warehouse>> Get(Guid id)
    {
        var warehouse = await _service.FindAsync(id);
        return warehouse == null ? NotFound() : Ok(warehouse);
    }

    /// <summary>
    /// 创建仓库与库存（同一 UOW）。服务端没有调用任何 Complete：
    /// 请求正常结束即由 ABP 自动提交事务，响应中的实体带有 Id/审计字段/并发戳。
    /// </summary>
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

    [HttpPut("{id:guid}/rename")]
    public Task<Warehouse> Rename(Guid id, [FromBody] RenameWarehouseRequest request)
    {
        return _service.RenameAsync(id, request.NewName);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        await _service.DeleteAsync(id);
        return NoContent();
    }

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
