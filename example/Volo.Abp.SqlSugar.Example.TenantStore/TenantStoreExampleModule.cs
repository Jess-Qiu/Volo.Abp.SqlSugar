using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using SqlSugar;
using Volo.Abp.AspNetCore.Mvc;
using Volo.Abp.Autofac;
using Volo.Abp.Data;
using Volo.Abp.Modularity;
using Volo.Abp.MultiTenancy;
using Volo.Abp.MultiTenancy.ConfigurationStore;
using Volo.Abp.SqlSugar.Logging;
using Volo.Abp.SqlSugar.MultiTenancy;
using Volo.Abp.Swashbuckle;

namespace Volo.Abp.SqlSugar.Example.TenantStore;

/// <summary>
/// 多租户配置 Provider 示例模块：先读 appsettings.json 的 Tenants，再叠加宿主库 Sqlite 租户表（数据库覆盖冲突项）。
/// </summary>
[DependsOn(
    typeof(AbpSqlSugarMultiTenancyModule),
    typeof(AbpAutofacModule),
    typeof(AbpAspNetCoreMvcModule),
    typeof(AbpSwashbuckleModule)
)]
public class TenantStoreExampleModule : AbpModule
{
    public static readonly Guid TenantAId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    public static readonly Guid TenantBId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    public static readonly Guid ConfigTenantId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    public static string HostDatabasePath =>
        Path.Combine(AppContext.BaseDirectory, "tenant-store-host.db");
    public static string TenantADatabasePath =>
        Path.Combine(AppContext.BaseDirectory, "tenant-store-a.db");
    public static string TenantBDatabasePath =>
        Path.Combine(AppContext.BaseDirectory, "tenant-store-b.db");

    public static string HostConnectionString => $"Data Source={HostDatabasePath}";
    public static string TenantAConnectionString => $"Data Source={TenantADatabasePath}";
    public static string TenantBConnectionString => $"Data Source={TenantBDatabasePath}";

    /// <summary>
    /// 配置默认宿主连接串、SqlSugar 多租户存储 Provider、默认仓储与 Swagger。
    /// </summary>
    /// <param name="context">服务配置上下文。</param>
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        // 共享实体与应用服务位于 Example.Shared 程序集，需显式加入约定注册扫描。
        context.Services.AddAssemblyOf<Shared.WarehouseAppService>();

        context.Services.Configure<AbpDbConnectionOptions>(options =>
        {
            options.ConnectionStrings.Default = HostConnectionString;
        });

        context.Services.Configure<AbpSqlSugarSqlLoggingOptions>(options =>
        {
            options.IsEnabled = true;
            options.ExecutingLogLevel = LogLevel.Debug;
            options.ExecutedLogLevel = LogLevel.Information;
            options.ErrorLogLevel = LogLevel.Error;
        });

        context.Services.Configure<AbpSqlSugarTenantStoreOptions>(options =>
        {
            options.DbType = DbType.Sqlite;
            options.AutoCreateTable = true;
            options.SeedTenants.Add(CreateSeed(TenantAId, "tenant-a", TenantAConnectionString));
            options.SeedTenants.Add(CreateSeed(TenantBId, "tenant-b", TenantBConnectionString));
        });

        context.Services.AddAbpSqlSugarDbContext<Shared.WarehouseDbContext>(options =>
        {
            options.AddDefaultRepositories(includeAllEntities: true);
        });

        context.Services.AddAbpSwaggerGen(options =>
        {
            options.SwaggerDoc(
                "v1",
                new OpenApiInfo
                {
                    Title = "Volo.Abp.SqlSugar TenantStore Provider API",
                    Version = "v1",
                    Description = "SqlSugar ITenantStore Provider 与独立数据库多租户路由演示。",
                }
            );
        });
    }

    /// <summary>
    /// 应用初始化时为宿主库和各租户独立库幂等建表，并写入可区分的演示仓库数据。
    /// </summary>
    /// <param name="context">应用初始化上下文。</param>
    /// <returns>表示初始化完成的异步任务。</returns>
    public override async Task OnApplicationInitializationAsync(
        ApplicationInitializationContext context
    )
    {
        // 提供程序模块作为依赖模块先完成租户注册表建表与种子写入；此处准备各业务库表。
        InitializeBusinessDatabase(HostConnectionString, null, "host");
        InitializeBusinessDatabase(TenantAConnectionString, TenantAId, "tenant-a");
        InitializeBusinessDatabase(TenantBConnectionString, TenantBId, "tenant-b");

        // appsettings.json 中静态配置的租户同样为其准备业务表，验证静态来源也参与连接串路由。
        var staticTenant = context
            .ServiceProvider.GetRequiredService<IOptionsMonitor<AbpDefaultTenantStoreOptions>>()
            .CurrentValue.Tenants?.FirstOrDefault(x => x.Id == ConfigTenantId);
        if (
            staticTenant?.ConnectionStrings != null
            && staticTenant.ConnectionStrings.TryGetValue(
                ConnectionStrings.DefaultConnectionStringName,
                out var staticConnString
            )
            && !string.IsNullOrWhiteSpace(staticConnString)
        )
        {
            InitializeBusinessDatabase(staticConnString, ConfigTenantId, "tenant-config");
        }

        await Task.CompletedTask;
    }

    private static void InitializeBusinessDatabase(
        string connectionString,
        Guid? tenantId,
        string label
    )
    {
        using var client = new SqlSugarClient(
            new ConnectionConfig
            {
                ConfigId = Guid.NewGuid().ToString("N"),
                DbType = DbType.Sqlite,
                ConnectionString = connectionString,
                IsAutoCloseConnection = true,
            }
        );

        client.CodeFirst.InitTables(typeof(Shared.Warehouse), typeof(Shared.StockItem));

        // 每个库只在首次为空时写入一条标识数据，重启后已有数据保持不变。
        if (client.Queryable<Shared.Warehouse>().Count() == 0)
        {
            client
                .Insertable(
                    new Shared.Warehouse
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        Code = "SEED-" + label,
                        Name = "Seed Warehouse in " + label,
                        CreationTime = DateTime.Now,
                        ConcurrencyStamp = Guid.NewGuid().ToString(),
                    }
                )
                .ExecuteCommand();
        }
    }

    private static TenantConfiguration CreateSeed(Guid id, string name, string connectionString)
    {
        var configuration = new TenantConfiguration(id, name, name.ToUpperInvariant())
        {
            ConnectionStrings = new ConnectionStrings
            {
                [ConnectionStrings.DefaultConnectionStringName] = connectionString,
            },
        };
        return configuration;
    }
}
