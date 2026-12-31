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

/// <summary>
/// 基础示例 ABP 模块：配置 Sqlite 连接串、SqlSugar 仓储、Swagger 以及启动时的 CodeFirst 建表。
/// </summary>
/// <remarks>
/// 依赖 AbpSqlSugarModule（SqlSugar 集成）、AbpAutofacModule（方法拦截）、AbpAspNetCoreMvcModule（MVC）与 AbpSwashbuckleModule（Swagger）。
/// </remarks>
[DependsOn(
    typeof(AbpSqlSugarModule),
    typeof(AbpAutofacModule),
    typeof(AbpAspNetCoreMvcModule),
    typeof(AbpSwashbuckleModule)
)]
public class WarehouseBasicModule : AbpModule
{
    /// <summary>
    /// Sqlite 数据库文件路径，位于应用程序输出目录下。
    /// </summary>
    public static string DatabasePath { get; } =
        Path.Combine(AppContext.BaseDirectory, "warehouse-basic.db");

    /// <summary>
    /// 默认连接串，指向本地 Sqlite 文件。
    /// </summary>
    public static string ConnectionString => $"Data Source={DatabasePath}";

    /// <summary>
    /// 配置基础示例所需的应用服务、数据库连接、SqlSugar 仓储与 Swagger 文档。
    /// </summary>
    /// <param name="context">ABP 服务配置上下文。</param>
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        // 共享库（实体/应用服务/事件日志）不在本模块程序集内，需要显式按约定注册。
        context.Services.AddAssemblyOf<WarehouseAppService>();

        // 将默认连接串指向演示用 Sqlite 数据库文件，供 SqlSugar 客户端解析。
        context.Services.Configure<AbpDbConnectionOptions>(options =>
        {
            options.ConnectionStrings.Default = ConnectionString;
        });

        // 注册 SqlSugar DbContext，并为包含的全部实体注册默认 IRepository（含通用仓储接口）。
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

    /// <summary>
    /// 应用初始化时通过 CodeFirst 初始化 Sqlite 演示库表结构。
    /// </summary>
    /// <param name="context">ABP 应用初始化上下文。</param>
    /// <returns>表示异步初始化操作的 <c>Task</c>。</returns>
    public override async Task OnApplicationInitializationAsync(
        ApplicationInitializationContext context
    )
    {
        // 独立创建一个临时 SqlSugarClient 专用于建表，不经过 UOW 管理，用完即释放。
        using var client = new SqlSugarClient(
            new ConnectionConfig
            {
                ConfigId = "WarehouseBasic",
                DbType = DbType.Sqlite,
                ConnectionString = ConnectionString,
                IsAutoCloseConnection = true,
            }
        );

        // 仅在数据库文件尚不存在时建表，避免每次启动重复初始化。
        if (!File.Exists(DatabasePath))
        {
            client.CodeFirst.InitTables(typeof(Warehouse), typeof(StockItem));
        }

        await Task.CompletedTask;
    }
}
