using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using SqlSugar;
using Volo.Abp.AspNetCore.Mvc;
using Volo.Abp.Autofac;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities.Events;
using Volo.Abp.EventBus.Distributed;
using Volo.Abp.EventBus.Local;
using Volo.Abp.Modularity;
using Volo.Abp.SqlSugar.DistributedEvents;
using Volo.Abp.SqlSugar.Example.Shared;
using Volo.Abp.Swashbuckle;

namespace Volo.Abp.SqlSugar.Example.Full;

/// <summary>
/// 完整示例 ABP 模块：在 SqlSugar 基础上额外配置多租户、软删除、本地领域事件与 Outbox/Inbox 事件盒演示。
/// </summary>
/// <remarks>
/// 依赖 AbpSqlSugarModule（SqlSugar 与 UOW 集成）、AbpAutofacModule（拦截器）、AbpAspNetCoreMvcModule（MVC）与 AbpSwashbuckleModule（Swagger）。
/// </remarks>
[DependsOn(
    typeof(AbpSqlSugarModule),
    typeof(AbpAutofacModule),
    typeof(AbpAspNetCoreMvcModule),
    typeof(AbpSwashbuckleModule)
)]
public class WarehouseFullModule : AbpModule
{
    /// <summary>
    /// Sqlite 数据库文件路径，位于应用程序输出目录下。
    /// </summary>
    public static string DatabasePath { get; } =
        Path.Combine(AppContext.BaseDirectory, "warehouse-full.db");

    /// <summary>
    /// 默认连接串，指向本地 Sqlite 文件。
    /// </summary>
    public static string ConnectionString => $"Data Source={DatabasePath}";

    /// <summary>
    /// 配置应用服务、Sqlite 连接串、SqlSugar 默认仓储、Outbox/Inbox 事件盒与 Swagger。
    /// </summary>
    /// <param name="context">ABP 服务配置上下文。</param>
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        // 共享库不在本模块程序集内，需要显式按约定注册其实体服务与事件日志。
        context.Services.AddAssemblyOf<WarehouseAppService>();

        // 配置默认连接串，多租户场景下未单独配置租户连接串时回退到该默认库。
        context.Services.Configure<AbpDbConnectionOptions>(options =>
        {
            options.ConnectionStrings.Default = ConnectionString;
        });

        // 为全部实体注册默认仓储；多租户与软删除过滤由 SqlSugarRepositoryFilterer 在查询时拼接。
        context.Services.AddAbpSqlSugarDbContext<WarehouseDbContext>(options =>
        {
            options.AddDefaultRepositories(includeAllEntities: true);
        });

        // 配置分布式事件盒：使用 SqlSugar 将 Outbox/Inbox 记录持久化到当前 DbContext 对应的业务库中。
        context.Services.Configure<AbpDistributedEventBusOptions>(options =>
        {
            options.Outboxes.Configure(config =>
            {
                config.UseSqlSugar<WarehouseDbContext>();
                // 本示例通过 API 手动查看/删除，禁止后台发送器抢先消费记录。
                config.IsSendingEnabled = false;
            });
            options.Inboxes.Configure(config =>
            {
                config.UseSqlSugar<WarehouseDbContext>();
                // 同上，Inbox 的状态迁移由演示 API 显式触发。
                config.IsProcessingEnabled = false;
            });
        });

        context.Services.AddAbpSwaggerGen(options =>
        {
            options.SwaggerDoc(
                "v1",
                new OpenApiInfo
                {
                    Title = "Volo.Abp.SqlSugar Full API",
                    Version = "v1",
                    Description =
                        "多租户、软删除、领域事件、并发、回滚与 Outbox/Inbox 演示（SqlSugar + Sqlite）。",
                }
            );
        });
    }

    /// <summary>
    /// 应用初始化时通过 CodeFirst 建表，并显式订阅仓库相关本地事件以写入内存事件日志。
    /// </summary>
    /// <param name="context">ABP 应用初始化上下文。</param>
    /// <returns>表示初始化操作的已完成 <c>Task</c>。</returns>
    public override Task OnApplicationInitializationAsync(ApplicationInitializationContext context)
    {
        using var client = new SqlSugarClient(
            new ConnectionConfig
            {
                ConfigId = "WarehouseFull",
                DbType = DbType.Sqlite,
                ConnectionString = ConnectionString,
                IsAutoCloseConnection = true,
            }
        );

        // InitTables 可重复执行；每次启动都检查四张表，旧数据库也能补齐事件盒表。
        client.CodeFirst.InitTables(
            typeof(Warehouse),
            typeof(StockItem),
            typeof(OutgoingEventRecord),
            typeof(IncomingEventRecord)
        );

        // 显式订阅本地事件，避免依赖事件处理器程序集扫描，便于观察完整流程。
        var localEventBus = context.ServiceProvider.GetRequiredService<ILocalEventBus>();
        var eventLog = context.ServiceProvider.GetRequiredService<WarehouseEventLog>();

        localEventBus.Subscribe<WarehouseCreatedEvent>(eventData =>
        {
            eventLog.Add(
                $"WarehouseCreatedEvent: Id={eventData.WarehouseId}, Code={eventData.Code}, Name={eventData.Name}"
            );
            return Task.CompletedTask;
        });
        localEventBus.Subscribe<WarehouseRenamedEvent>(eventData =>
        {
            eventLog.Add(
                $"WarehouseRenamedEvent: Id={eventData.WarehouseId}, NewName={eventData.NewName}"
            );
            return Task.CompletedTask;
        });
        localEventBus.Subscribe<EntityDeletedEventData<Warehouse>>(eventData =>
        {
            eventLog.Add(
                $"EntityDeletedEventData<Warehouse>: Id={eventData.Entity.Id}, Name={eventData.Entity.Name}, IsDeleted={eventData.Entity.IsDeleted}"
            );
            return Task.CompletedTask;
        });

        return Task.CompletedTask;
    }
}
