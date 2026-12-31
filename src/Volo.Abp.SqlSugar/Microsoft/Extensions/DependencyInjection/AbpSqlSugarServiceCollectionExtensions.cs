using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Volo.Abp;
using Volo.Abp.DependencyInjection;
using Volo.Abp.MultiTenancy;
using Volo.Abp.SqlSugar;
using Volo.Abp.SqlSugar.DependencyInjection;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// 提供 ABP SqlSugar 数据库上下文的服务注册扩展方法。
/// </summary>
public static class AbpSqlSugarServiceCollectionExtensions
{
    /// <summary>
    /// 注册 SqlSugar 数据库上下文、上下文替换映射及其约定式仓储。
    /// </summary>
    /// <typeparam name="TDbContext">要注册的数据库上下文类型。</typeparam>
    /// <param name="services">应用服务集合。</param>
    /// <param name="optionsBuilder">可选的数据库上下文注册选项配置委托，为 <c>null</c> 时不额外配置。</param>
    /// <returns>应用服务集合，便于链式调用。</returns>
    public static IServiceCollection AddAbpSqlSugarDbContext<TDbContext>(
        this IServiceCollection services,
        Action<IAbpCommonDbContextRegistrationOptionsBuilder>? optionsBuilder = null
    )
        where TDbContext : AbpSqlSugarDbContext
    {
        services.TryAddTransient<SqlSugarDbContextTypeProvider>();

        var options = new AbpSqlSugarDbContextRegistrationOptions(typeof(TDbContext), services);

        // 先从 ReplaceDbContext 特性收集替换声明，再交由 optionsBuilder 追加或调整。
        var replacedDbContextTypes = typeof(TDbContext)
            .GetCustomAttributes<ReplaceDbContextAttribute>(true)
            .SelectMany(x => x.ReplacedDbContextTypes)
            .ToList();

        foreach (var dbContextType in replacedDbContextTypes)
        {
            options.ReplaceDbContext(
                dbContextType.Type,
                multiTenancySides: dbContextType.MultiTenancySide
            );
        }

        optionsBuilder?.Invoke(options);

        // 被替换上下文的服务解析委托按当前租户侧动态路由到实际目标上下文，并同步保存替换映射供内部查询。
        foreach (var entry in options.ReplacedDbContextTypes)
        {
            var originalDbContextType = entry.Key.Type;
            var targetDbContextType = entry.Value ?? typeof(TDbContext);

            services.Replace(
                ServiceDescriptor.Transient(
                    originalDbContextType,
                    serviceProvider =>
                    {
                        var dbContextType = serviceProvider
                            .GetRequiredService<SqlSugarDbContextTypeProvider>()
                            .GetDbContextType(originalDbContextType);

                        return serviceProvider.GetRequiredService(dbContextType);
                    }
                )
            );

            services.Configure<AbpSqlSugarDbContextOptions>(dbContextOptions =>
            {
                var multiTenantDbContextType = new MultiTenantDbContextType(
                    originalDbContextType,
                    entry.Key.MultiTenancySide
                );

                dbContextOptions.DbContextReplacements[multiTenantDbContextType] =
                    targetDbContextType;
            });
        }

        new SqlSugarRepositoryRegistrar(options).AddRepositories();

        return services;
    }

    private sealed class SqlSugarDbContextTypeProvider
    {
        private readonly AbpSqlSugarDbContextOptions _options;
        private readonly ICurrentTenant _currentTenant;

        public SqlSugarDbContextTypeProvider(
            IOptions<AbpSqlSugarDbContextOptions> options,
            ICurrentTenant currentTenant
        )
        {
            _options = options.Value;
            _currentTenant = currentTenant;
        }

        public Type GetDbContextType(Type dbContextType)
        {
            return _options.GetReplacedTypeOrSelf(
                dbContextType,
                _currentTenant.GetMultiTenancySide()
            );
        }
    }

    private sealed class AbpSqlSugarDbContextOptions
    {
        public Dictionary<MultiTenantDbContextType, Type> DbContextReplacements { get; } = new();

        public Type GetReplacedTypeOrSelf(
            Type dbContextType,
            MultiTenancySides multiTenancySides = MultiTenancySides.Both
        )
        {
            var replacementType = dbContextType;

            // 沿替换链解析到最终类型；命中原始类型说明存在循环替换，立即抛出异常。
            while (true)
            {
                var foundType = DbContextReplacements.LastOrDefault(x =>
                    x.Key.Type == replacementType
                    && x.Key.MultiTenancySide.HasFlag(multiTenancySides)
                );

                if (foundType.Equals(default(KeyValuePair<MultiTenantDbContextType, Type>)))
                {
                    return replacementType;
                }

                if (foundType.Value == dbContextType)
                {
                    throw new AbpException(
                        "Circular DbContext replacement found for "
                            + dbContextType.AssemblyQualifiedName
                    );
                }

                replacementType = foundType.Value;
            }
        }
    }
}
