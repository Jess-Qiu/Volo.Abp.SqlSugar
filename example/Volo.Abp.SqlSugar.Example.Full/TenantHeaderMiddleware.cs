using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Volo.Abp.MultiTenancy;

namespace Volo.Abp.SqlSugar.Example.Full;

/// <summary>
/// 仅供演示的请求头租户解析器：X-Tenant-Id 必须是 GUID；缺省表示宿主。
/// 生产项目应使用 ABP 的租户解析与校验体系，不能信任未经认证的身份头。
/// </summary>
public class TenantHeaderMiddleware
{
    public const string HeaderName = "X-Tenant-Id";

    private readonly RequestDelegate _next;

    public TenantHeaderMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, ICurrentTenant currentTenant)
    {
        if (
            !context.Request.Headers.TryGetValue(HeaderName, out var values)
            || string.IsNullOrWhiteSpace(values.ToString())
        )
        {
            await _next(context);
            return;
        }

        if (!Guid.TryParse(values.ToString(), out var tenantId))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(
                new { error = $"{HeaderName} 必须是有效 GUID。" }
            );
            return;
        }

        using (currentTenant.Change(tenantId))
        {
            await _next(context);
        }
    }
}
