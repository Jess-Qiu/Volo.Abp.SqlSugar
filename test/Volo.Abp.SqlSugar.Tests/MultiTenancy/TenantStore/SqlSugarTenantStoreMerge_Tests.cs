using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;
using Volo.Abp.Data;
using Volo.Abp.MultiTenancy;
using Volo.Abp.MultiTenancy.ConfigurationStore;
using Xunit;

namespace Volo.Abp.SqlSugar.MultiTenancy.TenantStore;

public class SqlSugarTenantStoreMerge_Tests : SqlSugarTenantStoreTestBase
{
    private static readonly Guid ConfigOnlyId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid ConfigNameConflictId = Guid.Parse(
        "44444444-4444-4444-4444-444444444444"
    );
    private static readonly Guid ConfigRawId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    private readonly string _configOnlyDbPath = Path.Combine(
        Path.GetTempPath(),
        $"abp-sqlsugar-config-only-{Guid.NewGuid():N}.db"
    );

    private string ConfigOnlyConnectionString => $"Data Source={_configOnlyDbPath}";

    private readonly ITenantStore _tenantStore;
    private readonly SqlSugarTenantManager _manager;
    private readonly ICurrentTenant _currentTenant;
    private readonly IConnectionStringResolver _connectionStringResolver;

    public SqlSugarTenantStoreMerge_Tests()
    {
        _tenantStore = GetRequiredService<ITenantStore>();
        _manager = GetRequiredService<SqlSugarTenantManager>();
        _currentTenant = GetRequiredService<ICurrentTenant>();
        _connectionStringResolver = GetRequiredService<IConnectionStringResolver>();
    }

    protected override void BeforeAddApplication(IServiceCollection services)
    {
        base.BeforeAddApplication(services);

        // appsettings 的 Tenants 节正是绑定到 AbpDefaultTenantStoreOptions.Tenants；此处注入等价静态配置。
        services.Configure<AbpDefaultTenantStoreOptions>(options =>
        {
            options.Tenants = new[]
            {
                // 与种子租户 A 同 Id/同名，但连接串与 IsActive 不同：预期被数据库版本覆盖。
                new TenantConfiguration(TenantAId, "tenant-a")
                {
                    IsActive = false,
                    ConnectionStrings = new ConnectionStrings
                    {
                        ["Default"] = "Data Source=config-should-lose-a.db",
                    },
                },
                // 与种子租户 B 规范化名称相同但 Id 不同：合并列表中不能出现两个 TENANT-B。
                new TenantConfiguration(ConfigNameConflictId, "tenant-b", "TENANT-B")
                {
                    ConnectionStrings = new ConnectionStrings
                    {
                        ["Default"] = "Data Source=config-should-lose-b.db",
                    },
                },
                // 仅存在于 appsettings 中的租户。
                new TenantConfiguration(ConfigOnlyId, "tenant-config", "TENANT-CONFIG")
                {
                    ConnectionStrings = new ConnectionStrings
                    {
                        ["Default"] = ConfigOnlyConnectionString,
                    },
                },
                // 未提供 NormalizedName 的 JSON 常见写法：应自动按 Name 规范化补齐。
                new TenantConfiguration(ConfigRawId, "tenant-raw")
                {
                    NormalizedName = string.Empty,
                },
            };
        });
    }

    public override void Dispose()
    {
        base.Dispose();
        try
        {
            if (File.Exists(_configOnlyDbPath))
            {
                File.Delete(_configOnlyDbPath);
            }
        }
        catch (IOException)
        {
            // 忽略临时文件清理异常。
        }
    }

    [Fact]
    public async Task Merged_List_Should_Base_On_Config_And_Override_With_Database()
    {
        var merged = await _tenantStore.GetListAsync();

        merged.Count.ShouldBe(4);
        merged.Count(x => x.NormalizedName == "TENANT-B").ShouldBe(1);

        // appsettings 单独存在的记录保留，且缺失的 NormalizedName 被自动补齐。
        var configOnly = merged.Single(x => x.Id == ConfigOnlyId);
        configOnly.ConnectionStrings!["Default"].ShouldBe(ConfigOnlyConnectionString);
        merged.Single(x => x.Id == ConfigRawId).NormalizedName.ShouldBe("TENANT-RAW");

        // 同 Id 冲突：数据库覆盖 appsettings（连接串与 IsActive 均取数据库值）。
        var tenantA = await _tenantStore.FindAsync(TenantAId);
        tenantA.ShouldNotBeNull();
        tenantA.IsActive.ShouldBeTrue();
        tenantA.ConnectionStrings!["Default"].ShouldBe(TenantAConnectionString);

        // 同规范化名称冲突但 Id 不同：以数据库版本为准，被替换的静态 Id 查询不到。
        (await _tenantStore.FindAsync(ConfigNameConflictId)).ShouldBeNull();
        var byNameB = await _tenantStore.FindAsync("tenant-b");
        byNameB.ShouldNotBeNull();
        byNameB.Id.ShouldBe(TenantBId);
        byNameB.ConnectionStrings!["Default"].ShouldBe(TenantBConnectionString);
    }

    [Fact]
    public async Task Config_Only_Tenant_Should_Drive_Connection_String_Routing()
    {
        string? resolved;
        using (_currentTenant.Change(ConfigOnlyId))
        {
            resolved = await _connectionStringResolver.ResolveAsync("Default");
        }

        resolved.ShouldBe(ConfigOnlyConnectionString);
    }

    [Fact]
    public async Task Db_Override_Should_Take_Effect_And_Delete_Should_Fallback_To_Config()
    {
        // 仅 appsettings 存在时，数据库专用管理器查不到它。
        (await _manager.GetAsync(ConfigOnlyId)).ShouldBeNull();
        (await _tenantStore.FindAsync(ConfigOnlyId)).ShouldNotBeNull();

        // 写入同 Id 的数据库记录后立即覆盖静态配置，且合并总数不膨胀。
        await _manager.CreateAsync(
            new TenantConfiguration(ConfigOnlyId, "tenant-config")
            {
                ConnectionStrings = new ConnectionStrings
                {
                    ["Default"] = "Data Source=db-wins-over-config.db",
                },
            }
        );

        var overridden = await _tenantStore.FindAsync(ConfigOnlyId);
        overridden.ShouldNotBeNull();
        overridden.ConnectionStrings!["Default"].ShouldBe("Data Source=db-wins-over-config.db");
        (await _tenantStore.GetListAsync()).Count.ShouldBe(4);

        // 删除数据库覆盖记录后自动回落到 appsettings 原始配置。
        await _manager.DeleteAsync(ConfigOnlyId);

        var fallback = await _tenantStore.FindAsync(ConfigOnlyId);
        fallback.ShouldNotBeNull();
        fallback.ConnectionStrings!["Default"].ShouldBe(ConfigOnlyConnectionString);
        (await _tenantStore.GetListAsync()).Count.ShouldBe(4);
    }
}

public class SqlSugarTenantStoreCache_Tests
{
    [Fact]
    public void Cache_Should_Invalidate_On_OptionsMonitor_Change_And_Unsubscribe_On_Dispose()
    {
        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var monitor = new FakeTenantStoreOptionsMonitor(new AbpDefaultTenantStoreOptions());
        var cache = new SqlSugarTenantStoreCache(
            memoryCache,
            Microsoft.Extensions.Options.Options.Create(
                new AbpSqlSugarTenantStoreOptions { IsCacheEnabled = true }
            ),
            monitor
        );

        cache.SetSnapshot(new List<TenantConfiguration> { new(Guid.NewGuid(), "t1") });
        cache.GetSnapshot().ShouldNotBeNull();
        monitor.ListenerCount.ShouldBe(1);

        monitor.ChangeCurrentValue(new AbpDefaultTenantStoreOptions());
        cache.GetSnapshot().ShouldBeNull();

        cache.Dispose();
        monitor.ListenerCount.ShouldBe(0);
    }

    private sealed class FakeTenantStoreOptionsMonitor
        : IOptionsMonitor<AbpDefaultTenantStoreOptions>
    {
        private readonly List<Action<AbpDefaultTenantStoreOptions, string?>> _listeners = new();

        public FakeTenantStoreOptionsMonitor(AbpDefaultTenantStoreOptions initial)
        {
            CurrentValue = initial;
        }

        public AbpDefaultTenantStoreOptions CurrentValue { get; private set; }
        public int ListenerCount => _listeners.Count;

        public AbpDefaultTenantStoreOptions Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<AbpDefaultTenantStoreOptions, string?> listener)
        {
            _listeners.Add(listener);
            return new ActionDisposable(() => _listeners.Remove(listener));
        }

        public void ChangeCurrentValue(AbpDefaultTenantStoreOptions value)
        {
            CurrentValue = value;
            foreach (var listener in _listeners.ToArray())
            {
                listener(value, null);
            }
        }

        private sealed class ActionDisposable : IDisposable
        {
            private readonly Action _dispose;

            public ActionDisposable(Action dispose) => _dispose = dispose;

            public void Dispose() => _dispose();
        }
    }
}
