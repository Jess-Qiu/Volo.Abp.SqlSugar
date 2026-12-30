using System;
using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Volo.Abp.Autofac;
using Volo.Abp.Data;
using Volo.Abp.Modularity;

namespace Volo.Abp.SqlSugar.Example;

/// <summary>
/// 示例模块：注册 SqlSugar 适配层与示例数据库上下文。
/// 真实项目中只需要做同样的两件事：DependsOn(AbpSqlSugarModule) + AddAbpSqlSugarDbContext。
/// </summary>
[DependsOn(typeof(AbpSqlSugarModule), typeof(AbpAutofacModule))]
public class WarehouseDemoModule : AbpModule
{
    public static string DatabasePath { get; } =
        Path.Combine(AppContext.BaseDirectory, "warehouse-demo.db");

    public static string ConnectionString => $"Data Source={DatabasePath}";

    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.Configure<AbpDbConnectionOptions>(options =>
        {
            options.ConnectionStrings.Default = ConnectionString;
        });

        context.Services.AddAbpSqlSugarDbContext<WarehouseDbContext>(options =>
        {
            // includeAllEntities: true 表示为上下文内所有实体注册默认仓储；
            // 生产代码通常使用默认值（仅聚合根）。
            options.AddDefaultRepositories(includeAllEntities: true);
        });
    }
}
