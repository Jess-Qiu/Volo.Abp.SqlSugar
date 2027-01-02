using System;
using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Volo.Abp.Autofac;
using Volo.Abp.Data;
using Volo.Abp.Modularity;

namespace Volo.Abp.SqlSugar.MultiTenancy.TenantStore;

/// <summary>
/// Provider 集成测试专用宿主模块。
/// </summary>
[DependsOn(typeof(AbpSqlSugarMultiTenancyModule), typeof(AbpAutofacModule))]
public class SqlSugarTenantStoreTestModule : AbpModule
{
    /// <summary>
    /// 注册仅供业务路由测试使用的上下文与默认仓储。
    /// </summary>
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddAbpSqlSugarDbContext<TenantStoreTestDbContext>(options =>
        {
            options.AddDefaultRepositories(includeAllEntities: true);
        });
    }
}

/// <summary>
/// 测试用业务上下文，仅复用现有 <see cref="TestEntity"/> 验证不同连接串的隔离路由。
/// </summary>
[ConnectionStringName("Default")]
public class TenantStoreTestDbContext : AbpSqlSugarDbContext
{
    public override DbType DbType => DbType.Sqlite;

    public override IReadOnlyList<Type> GetEntityTypes()
    {
        return new[] { typeof(TestEntity) };
    }
}
