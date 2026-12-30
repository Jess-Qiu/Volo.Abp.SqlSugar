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
/// Provides registration helpers for ABP SqlSugar database contexts.
/// </summary>
public static class AbpSqlSugarServiceCollectionExtensions
{
    /// <summary>
    /// Registers a SqlSugar database context and its configured repositories.
    /// </summary>
    public static IServiceCollection AddAbpSqlSugarDbContext<TDbContext>(
        this IServiceCollection services,
        Action<IAbpCommonDbContextRegistrationOptionsBuilder>? optionsBuilder = null
    )
        where TDbContext : AbpSqlSugarDbContext
    {
        services.TryAddTransient<SqlSugarDbContextTypeProvider>();

        var options = new AbpSqlSugarDbContextRegistrationOptions(typeof(TDbContext), services);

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
