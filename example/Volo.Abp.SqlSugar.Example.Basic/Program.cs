using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Volo.Abp;
using Volo.Abp.Autofac;
using Volo.Abp.SqlSugar.Example.Basic;

var builder = WebApplication.CreateBuilder(args);

// ABP 的 Castle 拦截（[UnitOfWork] 等）依赖 Autofac 容器。
builder.Host.UseAutofac();
builder.Services.AddControllers();

await builder.Services.AddApplicationAsync<WarehouseBasicModule>();

var app = builder.Build();

await app.InitializeApplicationAsync();

app.UseSwagger();
app.UseAbpSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "SqlSugar Basic v1");
});

app.MapGet("/", () => Results.Redirect("/swagger"));
app.MapControllers();

await app.RunAsync("http://localhost:5101");
