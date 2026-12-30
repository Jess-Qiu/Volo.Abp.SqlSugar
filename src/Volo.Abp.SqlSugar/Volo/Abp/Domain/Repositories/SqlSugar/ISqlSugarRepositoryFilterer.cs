using SqlSugar;
using Volo.Abp.Domain.Entities;

namespace Volo.Abp.Domain.Repositories.SqlSugar;

/// <summary>
/// Applies ABP data filters to a SqlSugar query.
/// </summary>
public interface ISqlSugarRepositoryFilterer
{
    /// <summary>
    /// Applies the enabled soft-delete and multi-tenant filters.
    /// </summary>
    ISugarQueryable<TEntity> ApplyDataFilters<TEntity>(ISugarQueryable<TEntity> query)
        where TEntity : class, IEntity;
}
