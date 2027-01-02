using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Volo.Abp.Domain;
using Volo.Abp.Modularity;
using Volo.Abp.SqlSugar.Clients;
using Volo.Abp.SqlSugar.DistributedEvents;
using Volo.Abp.SqlSugar.Logging;
using Volo.Abp.Uow.SqlSugar;

namespace Volo.Abp.SqlSugar;

/// <summary>
/// ABP SqlSugar 集成模块，注册工作单元上下文提供器、客户端工厂与分布式事件盒基础设施。
/// </summary>
[DependsOn(typeof(AbpDddDomainModule))]
public class AbpSqlSugarModule : AbpModule
{
    /// <summary>
    /// 配置 SqlSugar 相关的依赖注入服务。
    /// </summary>
    /// <param name="context">服务配置上下文。</param>
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        // 默认将逻辑上下文绑定到当前 UOW；使用 TryAdd 以便宿主替换为自定义实现。
        context.Services.TryAddTransient(
            typeof(ISqlSugarDbContextProvider<>),
            typeof(UnitOfWorkSqlSugarDbContextProvider<>)
        );

        context.Services.TryAddTransient<IAbpSqlSugarClientFactory, AbpSqlSugarClientFactory>();
        context.Services.TryAddSingleton<
            IAbpSqlSugarSqlLoggingInstaller,
            AbpSqlSugarSqlLoggingInstaller
        >();
        context.Services.Configure<AbpSqlSugarSqlLoggingOptions>(_ => { });

        context.Services.ConfigureSqlSugarEventBoxes();
    }
}
