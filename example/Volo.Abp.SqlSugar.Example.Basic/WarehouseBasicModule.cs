using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using SqlSugar;
using Volo.Abp.AspNetCore.Mvc;
using Volo.Abp.Autofac;
using Volo.Abp.Data;
using Volo.Abp.Modularity;
using Volo.Abp.SqlSugar.Example.Shared;
using Volo.Abp.Swashbuckle;

namespace Volo.Abp.SqlSugar.Example.Basic;

[DependsOn(
    typeof(AbpSqlSugarModule),
    typeof(AbpAutofacModule),
    typeof(AbpAspNetCoreMvcModule),
    typeof(AbpSwashbuckleModule)
)]
public class WarehouseBasicModule : AbpModule
{
    public static string DatabasePath { get; } =
        Path.Combine(AppContext.BaseDirectory, "warehouse-basic.db");

    public static string ConnectionString => $"Data Source={DatabasePath}";

    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        // 共享库（实体/应用服务/事件日志）不在本模块程序集内，需要显式按约定注册。
        context.Services.AddAssemblyOf<WarehouseAppService>();

        context.Services.Configure<AbpDbConnectionOptions>(options =>
        {
            options.ConnectionStrings.Default = ConnectionString;
        });

        context.Services.AddAbpSqlSugarDbContext<WarehouseDbContext>(options =>
        {
            options.AddDefaultRepositories(includeAllEntities: true);
        });

        context.Services.AddAbpSwaggerGen(options =>
        {
            options.SwaggerDoc(
                "v1",
                new OpenApiInfo
                {
                    Title = "Volo.Abp.SqlSugar Basic API",
                    Version = "v1",
                    Description = "CRUD、工作单元与自动提交演示（SqlSugar + Sqlite）。",
                }
            );
        });
    }

    public override async Task OnApplicationInitializationAsync(
        ApplicationInitializationContext context
    )
    {
        using var client = new SqlSugarClient(
            new ConnectionConfig
            {
                ConfigId = "WarehouseBasic",
                DbType = DbType.Sqlite,
                ConnectionString = ConnectionString,
                IsAutoCloseConnection = true,
            }
        );

        if (!File.Exists(DatabasePath))
        {
            client.CodeFirst.InitTables(typeof(Warehouse), typeof(StockItem));
        }

        await Task.CompletedTask;
    }
}
