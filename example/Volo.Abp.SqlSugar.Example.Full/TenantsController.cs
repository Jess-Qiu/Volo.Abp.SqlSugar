using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Volo.Abp.MultiTenancy;
using Volo.Abp.SqlSugar.Example.Shared;

namespace Volo.Abp.SqlSugar.Example.Full;

[ApiController]
[Route("api/tenants")]
public class TenantsController : ControllerBase
{
    private readonly ICurrentTenant _currentTenant;
    private readonly WarehouseAppService _service;

    public TenantsController(ICurrentTenant currentTenant, WarehouseAppService service)
    {
        _currentTenant = currentTenant;
        _service = service;
    }

    [HttpGet("current")]
    public async Task<IActionResult> Current()
    {
        return Ok(
            new { tenantId = _currentTenant.Id, warehouseCount = await _service.CountAsync() }
        );
    }
}
