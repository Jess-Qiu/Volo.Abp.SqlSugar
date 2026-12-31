using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Volo.Abp;
using Volo.Abp.Autofac;
using Volo.Abp.SqlSugar.Example.Basic;

// 创建 WebApplication 宿主构建器，加载配置、日志与依赖注入容器。
var builder = WebApplication.CreateBuilder(args);

// ABP 的 Castle 拦截（[UnitOfWork] 等）依赖 Autofac 容器，需替换默认 DI 提供程序。
builder.Host.UseAutofac();
builder.Services.AddControllers();

// 注册 ABP 模块体系，由 WarehouseBasicModule 统一装配 SqlSugar、仓储与 Swagger 服务。
await builder.Services.AddApplicationAsync<WarehouseBasicModule>();

var app = builder.Build();

// 执行模块的 OnApplicationInitializationAsync，完成 CodeFirst 建表等启动初始化。
await app.InitializeApplicationAsync();

// 配置 Swagger 文档与 UI，便于在浏览器中直接调试演示接口。
app.UseSwagger();
app.UseAbpSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "SqlSugar Basic v1");
});

// 根路径重定向到 Swagger UI，并映射控制器路由。
app.MapGet("/", () => Results.Redirect("/swagger"));
app.MapControllers();

// 在固定端口 5101 启动 HTTP 监听。
await app.RunAsync("http://localhost:5101");
