using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Volo.Abp.MultiTenancy;

namespace Volo.Abp.SqlSugar.Example.TenantStore;

/// <summary>
/// 演示请求头租户解析器：读取 X-Tenant-Id（Guid），未提供时视为宿主上下文。
/// </summary>
public class TenantHeaderMiddleware
{
    public const string HeaderName = "X-Tenant-Id";

    private readonly RequestDelegate _next;

    /// <summary>
    /// 初始化中间件。
    /// </summary>
    /// <param name="next">管道中的下一个请求委托。</param>
    public TenantHeaderMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    /// <summary>
    /// 解析请求头并在作用域内切换当前租户。
    /// </summary>
    /// <param name="context">当前 HTTP 上下文。</param>
    /// <param name="currentTenant">ABP 当前租户访问器。</param>
    /// <returns>表示后续管道执行过程的异步任务。</returns>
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
                new { error = $"{HeaderName} 必须是有效的 Guid。" }
            );
            return;
        }

        using (currentTenant.Change(tenantId))
        {
            await _next(context);
        }
    }
}
