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
/// <remarks>
/// 同时依赖 <c>AbpAutofacModule</c> 与入口处的 <c>UseAutofac()</c> 配合，确保 ABP 动态代理拦截器（含工作单元拦截器）可用。
/// </remarks>
[DependsOn(typeof(AbpSqlSugarModule), typeof(AbpAutofacModule))]
public class WarehouseDemoModule : AbpModule
{
    /// <summary>
    /// 获取演示用 Sqlite 数据库文件的完整路径。
    /// </summary>
    /// <value>位于应用程序输出目录下的 warehouse-demo.db 文件路径。</value>
    public static string DatabasePath { get; } =
        Path.Combine(AppContext.BaseDirectory, "warehouse-demo.db");

    /// <summary>
    /// 获取指向演示数据库的 Sqlite 连接字符串。
    /// </summary>
    /// <value>与 Default 连接串名对应的 <c>Data Source</c> 连接字符串。</value>
    public static string ConnectionString => $"Data Source={DatabasePath}";

    /// <summary>
    /// 配置默认连接字符串并注册 SqlSugar 数据库上下文与默认仓储。
    /// </summary>
    /// <param name="context">ABP 服务配置上下文，提供 <c>IServiceCollection</c>。</param>
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        // 适配层根据 [ConnectionStringName("Default")] 从 AbpDbConnectionOptions 解析连接串；在代码中配置可省去 appsettings.json。
        context.Services.Configure<AbpDbConnectionOptions>(options =>
        {
            options.ConnectionStrings.Default = ConnectionString;
        });

        // AddAbpSqlSugarDbContext 注册 DbContext、UOW 级 DbContext 提供程序以及默认 IRepository 实现，
        // 使 WarehouseDemoService 能通过构造函数直接注入 IRepository<Warehouse, Guid> 等仓储。
        context.Services.AddAbpSqlSugarDbContext<WarehouseDbContext>(options =>
        {
            // includeAllEntities: true 表示为上下文内所有实体注册默认仓储；
            // 生产代码通常使用默认值（仅聚合根）。
            options.AddDefaultRepositories(includeAllEntities: true);
        });
    }
}
