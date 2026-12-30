using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Volo.Abp;
using Volo.Abp.Autofac;
using Volo.Abp.SqlSugar.Example.Full;

var builder = WebApplication.CreateBuilder(args);

// ABP 的 Castle 拦截（[UnitOfWork] 等）依赖 Autofac 容器。
builder.Host.UseAutofac();
builder.Services.AddControllers();

await builder.Services.AddApplicationAsync<WarehouseFullModule>();

var app = builder.Build();

await app.InitializeApplicationAsync();

// 在 MVC/工作单元管道之前设置当前租户，并在请求结束后自动还原。
app.UseMiddleware<TenantHeaderMiddleware>();

app.UseSwagger();
app.UseAbpSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "SqlSugar Full v1");
});

app.MapGet("/", () => Results.Redirect("/swagger"));
app.MapControllers();

await app.RunAsync("http://localhost:5102");
