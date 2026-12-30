using Microsoft.Extensions.DependencyInjection;
using Volo.Abp.Autofac;
using Volo.Abp.Modularity;

namespace Volo.Abp.SqlSugar;

[DependsOn(typeof(AbpSqlSugarModule), typeof(AbpAutofacModule))]
public class SqlSugarTestModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddAbpSqlSugarDbContext<SqlSugarTestDbContext>(options =>
        {
            options.AddDefaultRepositories(includeAllEntities: true);
        });

        context.Services.AddAbpSqlSugarDbContext<SecondSqlSugarTestDbContext>(options =>
        {
            options.AddDefaultRepositories(includeAllEntities: true);
        });
    }
}
