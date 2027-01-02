using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Volo.Abp;
using Volo.Abp.Data;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.MultiTenancy;
using Xunit;

namespace Volo.Abp.SqlSugar.MultiTenancy.TenantStore;

public class SqlSugarTenantStore_Tests : SqlSugarTenantStoreTestBase
{
    private readonly ITenantStore _tenantStore;
    private readonly SqlSugarTenantStore _sqlSugarTenantStore;
    private readonly SqlSugarTenantManager _manager;
    private readonly ICurrentTenant _currentTenant;
    private readonly IRepository<TestEntity, Guid> _repository;

    public SqlSugarTenantStore_Tests()
    {
        _tenantStore = GetRequiredService<ITenantStore>();
        _sqlSugarTenantStore = GetRequiredService<SqlSugarTenantStore>();
        _manager = GetRequiredService<SqlSugarTenantManager>();
        _currentTenant = GetRequiredService<ICurrentTenant>();
        _repository = GetRequiredService<IRepository<TestEntity, Guid>>();
    }

    [Fact]
    public void Should_Replace_Default_TenantStore()
    {
        _tenantStore.ShouldBeOfType<SqlSugarTenantStore>();
    }

    [Fact]
    public async Task Find_By_Id_And_Name_Should_Return_Seeded_Tenants()
    {
        var byId = await _tenantStore.FindAsync(TenantAId);
        byId.ShouldNotBeNull();
        byId.Name.ShouldBe("tenant-a");
        byId.NormalizedName.ShouldBe("TENANT-A");
        byId.ConnectionStrings.ShouldNotBeNull();
        byId.ConnectionStrings![ConnectionStrings.DefaultConnectionStringName]
            .ShouldBe(TenantAConnectionString);

        var byName = await _tenantStore.FindAsync("tenant-a");
        byName.ShouldNotBeNull();
        byName.Id.ShouldBe(TenantAId);

        (await _tenantStore.FindAsync(Guid.NewGuid())).ShouldBeNull();
        (await _tenantStore.FindAsync("missing-tenant")).ShouldBeNull();

        var all = await _tenantStore.GetListAsync();
        all.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Store_Reads_Should_Work_Outside_Uow_In_Tenant_Context_Without_Recursion()
    {
        using (_currentTenant.Change(TenantAId))
        {
            // 不开启任何 UOW 且处于租户上下文中调用 Store，验证不会触发连接串解析递归或无 UOW 异常。
            var tenant = await _tenantStore.FindAsync(TenantAId);
            tenant.ShouldNotBeNull();
            tenant.Id.ShouldBe(TenantAId);

            var byName = await _tenantStore.FindAsync("TENANT-B");
            byName.ShouldNotBeNull();
            byName.Id.ShouldBe(TenantBId);
        }
    }

    [Fact]
    public async Task Tenant_Databases_Should_Be_Routed_By_Store_ConnectionStrings()
    {
        using (_currentTenant.Change(TenantAId))
        {
            await WithUnitOfWorkAsync(async () =>
                await _repository.InsertAsync(new TestEntity { Name = "a-item" })
            );
        }

        using (_currentTenant.Change(TenantBId))
        {
            await WithUnitOfWorkAsync(async () =>
                await _repository.InsertAsync(new TestEntity { Name = "b-item" })
            );
        }

        await WithUnitOfWorkAsync(async () =>
            await _repository.InsertAsync(new TestEntity { Name = "host-item" })
        );

        using (_currentTenant.Change(TenantAId))
        {
            var items = await WithGetListAsync();
            items.Count.ShouldBe(1);
            items[0].Name.ShouldBe("a-item");
        }

        using (_currentTenant.Change(TenantBId))
        {
            var items = await WithGetListAsync();
            items.Count.ShouldBe(1);
            items[0].Name.ShouldBe("b-item");
        }

        await WithUnitOfWorkAsync(async () =>
        {
            var items = await _repository.GetListAsync();
            items.Count.ShouldBe(1);
            items[0].Name.ShouldBe("host-item");
        });

        using var clientA = CreateClient(TenantAConnectionString);
        (await clientA.Queryable<TestEntity>().CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Cache_Should_Hit_And_Manager_Writes_Should_Invalidate()
    {
        var initial = await _tenantStore.FindAsync(TenantAId);
        initial.ShouldNotBeNull();

        // 绕过 Store 直接修改数据库记录，Store 下一次读取仍命中缓存中的旧值。
        using (var rawClient = CreateClient(HostConnectionString))
        {
            var record = await rawClient
                .Queryable<SqlSugarTenantRecord>()
                .Where(x => x.Id == TenantAId)
                .FirstAsync();
            record.ConnectionStringsJson = "{\"Default\":\"Data Source=direct.db\"}";
            await rawClient.Updateable(record).ExecuteCommandAsync();
        }

        var cached = await _tenantStore.FindAsync(TenantAId);
        cached.ShouldNotBeNull();
        cached
            .ConnectionStrings![ConnectionStrings.DefaultConnectionStringName]
            .ShouldBe(TenantAConnectionString);

        // 通过 Manager 更新会清理缓存，随后 Store 立即读到最新连接串。
        var newConnectionString = $"Data Source=updated-{Guid.NewGuid():N}.db";
        await _manager.UpdateAsync(
            TenantAId,
            new TenantConfiguration(TenantAId, "tenant-a")
            {
                ConnectionStrings = new ConnectionStrings
                {
                    [ConnectionStrings.DefaultConnectionStringName] = newConnectionString,
                },
            }
        );

        var updated = await _tenantStore.FindAsync(TenantAId);
        updated.ShouldNotBeNull();
        updated
            .ConnectionStrings![ConnectionStrings.DefaultConnectionStringName]
            .ShouldBe(newConnectionString);

        // 清理临时改写的非预期文件（Sqlite 只有在真正连库时才会创建文件，这里通常不存在）。
        var listBefore = await _tenantStore.GetListAsync();
        listBefore.Count.ShouldBe(2);

        var created = await _manager.CreateAsync(
            new TenantConfiguration(Guid.Empty, "tenant-c")
            {
                ConnectionStrings = new ConnectionStrings
                {
                    [ConnectionStrings.DefaultConnectionStringName] = "Data Source=c.db",
                },
            }
        );
        (await _tenantStore.GetListAsync()).Count.ShouldBe(3);

        await _manager.DeleteAsync(created.Id);
        (await _tenantStore.GetListAsync()).Count.ShouldBe(2);
        (await _tenantStore.FindAsync(created.Id)).ShouldBeNull();
    }

    [Fact]
    public async Task Manager_Crud_Should_Roundtrip_Special_Strings_And_Validate()
    {
        var specialConnectionString = "Server=localhost;Password=\"p@ss;123\";Remark=中文\"引号'";
        var created = await _manager.CreateAsync(
            new TenantConfiguration(Guid.Empty, "Tenant-Special")
            {
                ConnectionStrings = new ConnectionStrings
                {
                    [ConnectionStrings.DefaultConnectionStringName] = specialConnectionString,
                },
            }
        );

        created.Id.ShouldNotBe(Guid.Empty);
        created.NormalizedName.ShouldBe("TENANT-SPECIAL");

        var found = await _tenantStore.FindAsync("tenant-special");
        found.ShouldNotBeNull();
        found
            .ConnectionStrings![ConnectionStrings.DefaultConnectionStringName]
            .ShouldBe(specialConnectionString);

        await Should.ThrowAsync<AbpException>(async () =>
            await _manager.CreateAsync(new TenantConfiguration(Guid.Empty, "tenant-special"))
        );

        // 改名后旧名称缓存必须失效。
        var renamed = await _manager.UpdateAsync(
            created.Id,
            new TenantConfiguration(created.Id, "tenant-renamed")
            {
                ConnectionStrings = new ConnectionStrings(),
                IsActive = false,
            }
        );
        renamed.IsActive.ShouldBeFalse();
        (await _tenantStore.FindAsync("TENANT-SPECIAL")).ShouldBeNull();
        (await _tenantStore.FindAsync("TENANT-RENAMED")).ShouldNotBeNull();

        // 清空连接串也应覆盖旧 JSON 而非残留旧值。
        var cleared = await _manager.UpdateAsync(
            created.Id,
            new TenantConfiguration(created.Id, "tenant-renamed") { ConnectionStrings = null }
        );
        cleared.ConnectionStrings.ShouldNotBeNull();
        cleared.ConnectionStrings.Count.ShouldBe(0);

        await _manager.DeleteAsync(created.Id);
        (await _tenantStore.FindAsync(created.Id)).ShouldBeNull();
        (await _tenantStore.FindAsync(TenantAId)).ShouldNotBeNull();
    }

    private async Task<List<TestEntity>> WithGetListAsync()
    {
        List<TestEntity> items = new();
        await WithUnitOfWorkAsync(async () => items = await _repository.GetListAsync());
        return items;
    }
}

public class SqlSugarTenantStoreOptionsBinding_Tests
{
    [Fact]
    public void Configuration_Section_Should_Bind_Options()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["SqlSugarMultiTenancy:DbType"] = "SqlServer",
                    ["SqlSugarMultiTenancy:IsCacheEnabled"] = "false",
                    ["SqlSugarMultiTenancy:ConnectionStringName"] = "TenantRegistry",
                    ["SqlSugarMultiTenancy:CacheDuration"] = "00:01:00",
                }
            )
            .Build();

        var services = new ServiceCollection();
        services.Configure<AbpSqlSugarTenantStoreOptions>(
            config.GetSection(AbpSqlSugarTenantStoreOptions.ConfigurationSectionName)
        );

        using var provider = services.BuildServiceProvider();
        var options = provider
            .GetRequiredService<Microsoft.Extensions.Options.IOptions<AbpSqlSugarTenantStoreOptions>>()
            .Value;
        options.DbType.ShouldBe(global::SqlSugar.DbType.SqlServer);
        options.IsCacheEnabled.ShouldBeFalse();
        options.ConnectionStringName.ShouldBe("TenantRegistry");
        options.CacheDuration.ShouldBe(TimeSpan.FromMinutes(1));
    }
}
