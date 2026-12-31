using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Volo.Abp.MultiTenancy;
using Volo.Abp.SqlSugar.Example.Shared;

namespace Volo.Abp.SqlSugar.Example.Full;

/// <summary>
/// 多租户演示接口：查看当前解析到的租户上下文，并验证多租户数据过滤效果。
/// </summary>
[ApiController]
[Route("api/tenants")]
public class TenantsController : ControllerBase
{
    private readonly ICurrentTenant _currentTenant;
    private readonly WarehouseAppService _service;

    /// <summary>
    /// 初始化多租户演示控制器。
    /// </summary>
    /// <param name="currentTenant">当前租户访问器，反映 <c>TenantHeaderMiddleware</c> 设置的租户上下文。</param>
    /// <param name="service">仓库应用服务，用于统计当前租户可见的仓库数量。</param>
    public TenantsController(ICurrentTenant currentTenant, WarehouseAppService service)
    {
        _currentTenant = currentTenant;
        _service = service;
    }

    /// <summary>
    /// 返回当前租户 ID 与该租户可见的仓库总数（未指定 X-Tenant-Id 时为宿主视角）。
    /// </summary>
    /// <returns>异步任务，完成后返回包含 <c>tenantId</c> 与 <c>warehouseCount</c> 的 JSON。</returns>
    [HttpGet("current")]
    public async Task<IActionResult> Current()
    {
        return Ok(
            new { tenantId = _currentTenant.Id, warehouseCount = await _service.CountAsync() }
        );
    }
}
