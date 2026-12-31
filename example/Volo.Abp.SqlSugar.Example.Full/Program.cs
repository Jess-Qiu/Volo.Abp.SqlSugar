using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Volo.Abp;
using Volo.Abp.Autofac;
using Volo.Abp.SqlSugar.Example.Full;

// 创建 WebApplication 宿主构建器，加载配置、日志与依赖注入容器。
var builder = WebApplication.CreateBuilder(args);

// ABP 的 Castle 拦截（[UnitOfWork]、多租户与审计拦截等）依赖 Autofac 容器，需替换默认 DI 提供程序。
builder.Host.UseAutofac();
builder.Services.AddControllers();

// 注册 ABP 模块体系，由 WarehouseFullModule 装配 SqlSugar、事件盒与多租户演示服务。
await builder.Services.AddApplicationAsync<WarehouseFullModule>();

var app = builder.Build();

// 执行模块初始化：CodeFirst 创建业务表与事件盒表，并订阅本地领域事件。
await app.InitializeApplicationAsync();

// 在 MVC/工作单元管道之前设置当前租户，并在请求结束后自动还原。
app.UseMiddleware<TenantHeaderMiddleware>();

// 启用 Swagger 文档与 UI。
app.UseSwagger();
app.UseAbpSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "SqlSugar Full v1");
});

// 根路径重定向到 Swagger UI，并映射控制器路由。
app.MapGet("/", () => Results.Redirect("/swagger"));
app.MapControllers();

// 在固定端口 5102 启动 HTTP 监听。
await app.RunAsync("http://localhost:5102");
