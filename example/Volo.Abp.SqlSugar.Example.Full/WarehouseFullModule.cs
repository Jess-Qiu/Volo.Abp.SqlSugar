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

[DependsOn(
    typeof(AbpSqlSugarModule),
    typeof(AbpAutofacModule),
    typeof(AbpAspNetCoreMvcModule),
    typeof(AbpSwashbuckleModule)
)]
public class WarehouseFullModule : AbpModule
{
    public static string DatabasePath { get; } =
        Path.Combine(AppContext.BaseDirectory, "warehouse-full.db");

    public static string ConnectionString => $"Data Source={DatabasePath}";

    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        // 共享库不在本模块程序集内，需要显式按约定注册其实体服务与事件日志。
        context.Services.AddAssemblyOf<WarehouseAppService>();

        context.Services.Configure<AbpDbConnectionOptions>(options =>
        {
            options.ConnectionStrings.Default = ConnectionString;
        });

        context.Services.AddAbpSqlSugarDbContext<WarehouseDbContext>(options =>
        {
            options.AddDefaultRepositories(includeAllEntities: true);
        });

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
