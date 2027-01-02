using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Volo.Abp.Data;
using Volo.Abp.MultiTenancy;
using Volo.Abp.Testing;
using Volo.Abp.Uow;

namespace Volo.Abp.SqlSugar.MultiTenancy.TenantStore;

/// <summary>
/// 租户配置 Provider 测试基座：宿主库与两个租户库分别使用独立临时 Sqlite 文件。
/// </summary>
public abstract class SqlSugarTenantStoreTestBase : AbpIntegratedTest<SqlSugarTenantStoreTestModule>
{
    protected static readonly Guid TenantAId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    protected static readonly Guid TenantBId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly string _hostDbPath = CreateTempDbPath("host");
    private readonly string _tenantADbPath = CreateTempDbPath("tenant-a");
    private readonly string _tenantBDbPath = CreateTempDbPath("tenant-b");

    protected string HostConnectionString => $"Data Source={_hostDbPath}";
    protected string TenantAConnectionString => $"Data Source={_tenantADbPath}";
    protected string TenantBConnectionString => $"Data Source={_tenantBDbPath}";

    protected override void BeforeAddApplication(IServiceCollection services)
    {
        services.Configure<AbpDbConnectionOptions>(options =>
        {
            options.ConnectionStrings.Default = HostConnectionString;
        });
        services.Configure<AbpSqlSugarTenantStoreOptions>(options =>
        {
            options.DbType = DbType.Sqlite;
            options.AutoCreateTable = true;
            options.IsCacheEnabled = true;
            options.SeedTenants.Add(
                CreateSeedTenant(TenantAId, "tenant-a", TenantAConnectionString)
            );
            options.SeedTenants.Add(
                CreateSeedTenant(TenantBId, "tenant-b", TenantBConnectionString)
            );
        });
    }

    protected override void SetAbpApplicationCreationOptions(AbpApplicationCreationOptions options)
    {
        options.UseAutofac();
    }

    protected override void AfterInitialize()
    {
        foreach (
            var connectionString in new[]
            {
                HostConnectionString,
                TenantAConnectionString,
                TenantBConnectionString,
            }
        )
        {
            using var client = CreateClient(connectionString);
            client.CodeFirst.InitTables(typeof(TestEntity), typeof(SqlSugarTenantRecord));
        }
    }

    protected static SqlSugarClient CreateClient(string connectionString)
    {
        return new SqlSugarClient(
            new ConnectionConfig
            {
                DbType = DbType.Sqlite,
                ConnectionString = connectionString,
                IsAutoCloseConnection = true,
            }
        );
    }

    protected async Task WithUnitOfWorkAsync(Func<Task> action)
    {
        using var uow = GetRequiredService<IUnitOfWorkManager>()
            .Begin(requiresNew: true, isTransactional: true);
        await action();
        await uow.CompleteAsync();
    }

    public override void Dispose()
    {
        base.Dispose();

        foreach (var path in new[] { _hostDbPath, _tenantADbPath, _tenantBDbPath })
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
                // 临时文件被操作系统句柄短暂占用时交由系统清理。
            }
        }
    }

    private static string CreateTempDbPath(string prefix)
    {
        return Path.Combine(
            Path.GetTempPath(),
            $"abp-sqlsugar-tenantstore-{prefix}-{Guid.NewGuid():N}.db"
        );
    }

    private static TenantConfiguration CreateSeedTenant(
        Guid id,
        string name,
        string connectionString
    )
    {
        var configuration = new TenantConfiguration(id, name, name.ToUpperInvariant())
        {
            ConnectionStrings = new ConnectionStrings(),
        };
        configuration.ConnectionStrings[ConnectionStrings.DefaultConnectionStringName] =
            connectionString;
        return configuration;
    }
}
