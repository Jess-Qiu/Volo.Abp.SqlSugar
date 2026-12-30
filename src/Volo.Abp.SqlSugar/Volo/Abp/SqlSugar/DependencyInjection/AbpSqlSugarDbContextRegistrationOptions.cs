using System;
using Microsoft.Extensions.DependencyInjection;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Entities;

namespace Volo.Abp.SqlSugar.DependencyInjection;

/// <summary>
/// Configures repositories and entity-specific options for a SqlSugar database context.
/// </summary>
public class AbpSqlSugarDbContextRegistrationOptions : AbpCommonDbContextRegistrationOptions
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AbpSqlSugarDbContextRegistrationOptions"/> class.
    /// </summary>
    public AbpSqlSugarDbContextRegistrationOptions(
        Type originalDbContextType,
        IServiceCollection services
    )
        : base(originalDbContextType, services) { }

    /// <summary>
    /// Configures the SqlSugar-specific options of an entity.
    /// </summary>
    public void Entity<TEntity>(Action<AbpSqlSugarEntityOptions<TEntity>> optionsAction)
        where TEntity : IEntity
    {
        Services.Configure<AbpSqlSugarOptions>(options => options.Entity(optionsAction));
    }
}
