using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Volo.Abp;
using Volo.Abp.Autofac;
using Volo.Abp.SqlSugar.Example.TenantStore;

var builder = WebApplication.CreateBuilder(args);

// ABP 的 UOW 与方法拦截依赖 Autofac 容器。
builder.Host.UseAutofac();
builder.Services.AddControllers();
builder.Services.AddAssemblyOf<Program>();

await builder.Services.AddApplicationAsync<TenantStoreExampleModule>();

var app = builder.Build();

await app.InitializeApplicationAsync();

// 演示租户解析：在 MVC 管道之前从请求头设置 ICurrentTenant。
app.UseMiddleware<TenantHeaderMiddleware>();

app.UseSwagger();
app.UseAbpSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "SqlSugar TenantStore Provider v1");
});

app.MapGet("/", () => Results.Redirect("/swagger"));
app.MapControllers();

await app.RunAsync("http://localhost:5103");
