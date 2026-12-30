using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Volo.Abp.SqlSugar.Example.Shared;

namespace Volo.Abp.SqlSugar.Example.Full;

[ApiController]
[Route("api/warehouses")]
public class WarehousesController : ControllerBase
{
    private readonly WarehouseAppService _service;

    public WarehousesController(WarehouseAppService service)
    {
        _service = service;
    }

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

    /// <summary>返回文本中包含 AbpDbConcurrencyException 即表示过期并发戳已被拒绝。</summary>
    [HttpPost("{id:guid}/concurrency-demo")]
    public Task<string> ConcurrencyDemo(Guid id)
    {
        return _service.ConcurrencyDemoAsync(id);
    }

    /// <summary>异常必须冒泡到 ABP，不能在此 Action 内吞掉，否则事务会被提交。</summary>
    [HttpPost("rollback-demo")]
    public async Task<IActionResult> RollbackDemo([FromBody] string code)
    {
        await _service.CreateThenThrowAsync(code);
        return Ok(new { expected = "不会执行到这里" });
    }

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
