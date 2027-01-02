using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Volo.Abp.Modularity;
using Volo.Abp.MultiTenancy;
using Volo.Abp.SqlSugar.MultiTenancy.Internal;

namespace Volo.Abp.SqlSugar.MultiTenancy;

/// <summary>
/// 基于 SqlSugar 的多租户配置 Provider 模块：将默认配置存储替换为 appsettings（Tenants）与数据库租户表的合并存储（数据库优先）。
/// </summary>
[DependsOn(typeof(AbpSqlSugarModule), typeof(AbpMultiTenancyModule))]
public class AbpSqlSugarMultiTenancyModule : AbpModule
{
    /// <summary>
    /// 注册内存缓存、Provider 选项、内部数据访问组件，并替换默认的 <see cref="ITenantStore"/>。
    /// </summary>
    /// <param name="context">服务配置上下文。</param>
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddMemoryCache();
        context.Services.Configure<AbpSqlSugarTenantStoreOptions>(
            context
                .Services.GetConfiguration()
                .GetSection(AbpSqlSugarTenantStoreOptions.ConfigurationSectionName)
        );

        context.Services.TryAddTransient<SqlSugarTenantClientFactory>();
        context.Services.TryAddSingleton<SqlSugarTenantStoreCache>();

        // DefaultTenantStore 通过 TryRegister 注册；此处显式 Replace 保证模块加载后生效，
        // 同时仍允许后续业务模块在其 ConfigureServices 中自行覆盖。
        context.Services.Replace(ServiceDescriptor.Transient<ITenantStore, SqlSugarTenantStore>());
    }

    /// <summary>
    /// 同步初始化入口：供同步初始化宿主（如部分集成测试基座）执行自动建表与种子写入。
    /// </summary>
    /// <param name="context">应用初始化上下文。</param>
    public override void OnApplicationInitialization(ApplicationInitializationContext context)
    {
        InitializeTenantStoreAsync(context.ServiceProvider).GetAwaiter().GetResult();
    }

    /// <summary>
    /// 异步初始化入口：供异步初始化的 Web/控制台宿主执行自动建表与种子写入。
    /// </summary>
    /// <param name="context">应用初始化上下文。</param>
    /// <returns>表示异步初始化过程的 <c>Task</c>。</returns>
    public override Task OnApplicationInitializationAsync(ApplicationInitializationContext context)
    {
        return InitializeTenantStoreAsync(context.ServiceProvider);
    }

    private static async Task InitializeTenantStoreAsync(IServiceProvider serviceProvider)
    {
        var options = serviceProvider
            .GetRequiredService<IOptions<AbpSqlSugarTenantStoreOptions>>()
            .Value;
        if (!options.AutoCreateTable && options.SeedTenants.Count == 0)
        {
            return;
        }

        var initializer = serviceProvider.GetRequiredService<SqlSugarTenantStoreInitializer>();

        // 仅在自动建表开启或配置了种子数据时才触碰数据库，默认纯手动初始化场景不受影响。
        await initializer.EnsureTableAsync();

        if (options.SeedTenants.Count > 0)
        {
            await initializer.SeedAsync();
        }
    }
}
