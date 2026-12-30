using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Volo.Abp.Domain;
using Volo.Abp.Modularity;
using Volo.Abp.SqlSugar.Clients;
using Volo.Abp.SqlSugar.DistributedEvents;
using Volo.Abp.Uow.SqlSugar;

namespace Volo.Abp.SqlSugar;

[DependsOn(typeof(AbpDddDomainModule))]
public class AbpSqlSugarModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.TryAddTransient(
            typeof(ISqlSugarDbContextProvider<>),
            typeof(UnitOfWorkSqlSugarDbContextProvider<>)
        );

        context.Services.TryAddTransient<IAbpSqlSugarClientFactory, AbpSqlSugarClientFactory>();

        context.Services.ConfigureSqlSugarEventBoxes();
    }
}
