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
    /// <summary>
    /// 承载租户 ID 的 HTTP 请求头名称。
    /// </summary>
    public const string HeaderName = "X-Tenant-Id";

    private readonly RequestDelegate _next;

    /// <summary>
    /// 初始化租户请求头中间件。
    /// </summary>
    /// <param name="next">管道中的下一个请求委托。</param>
    public TenantHeaderMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    /// <summary>
    /// 解析请求头并在其作用域内切换当前租户后执行后续请求管道。
    /// </summary>
    /// <param name="context">当前 HTTP 上下文。</param>
    /// <param name="currentTenant">ABP 当前租户访问器，由请求作用域注入。</param>
    /// <returns>表示中间件处理过程的 <c>Task</c>。</returns>
    public async Task InvokeAsync(HttpContext context, ICurrentTenant currentTenant)
    {
        // 未携带请求头或值为空白时保持默认上下文（宿主），直接放行到下一级中间件。
        if (
            !context.Request.Headers.TryGetValue(HeaderName, out var values)
            || string.IsNullOrWhiteSpace(values.ToString())
        )
        {
            await _next(context);
            return;
        }

        // 请求头非合法 GUID 时直接短路返回 400，不进入后续控制器与工作单元。
        if (!Guid.TryParse(values.ToString(), out var tenantId))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(
                new { error = $"{HeaderName} 必须是有效 GUID。" }
            );
            return;
        }

        // 作用域边界：using 仅包裹 _next 调用，使后续控制器/UOW 在租户上下文中执行；
        // 离开 using（后续管道完成或抛出异常）时自动 Dispose，还原进入前的租户状态。
        using (currentTenant.Change(tenantId))
        {
            await _next(context);
        }
    }
}
