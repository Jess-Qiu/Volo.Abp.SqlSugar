using System;
using System.Linq.Expressions;
using SqlSugar;
using Volo.Abp.Data;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Entities;
using Volo.Abp.MultiTenancy;

namespace Volo.Abp.Domain.Repositories.SqlSugar;

/// <summary>
/// Applies ABP soft-delete and multi-tenant filters to SqlSugar queries.
/// </summary>
public class SqlSugarRepositoryFilterer : ISqlSugarRepositoryFilterer, ITransientDependency
{
    /// <summary>
    /// Gets the ABP data filter service.
    /// </summary>
    protected IDataFilter DataFilter { get; }

    /// <summary>
    /// Gets the current tenant accessor.
    /// </summary>
    protected ICurrentTenant CurrentTenant { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="SqlSugarRepositoryFilterer"/> class.
    /// </summary>
    public SqlSugarRepositoryFilterer(IDataFilter dataFilter, ICurrentTenant currentTenant)
    {
        DataFilter = dataFilter;
        CurrentTenant = currentTenant;
    }

    /// <inheritdoc />
    public virtual ISugarQueryable<TEntity> ApplyDataFilters<TEntity>(
        ISugarQueryable<TEntity> query
    )
        where TEntity : class, IEntity
    {
        if (
            typeof(ISoftDelete).IsAssignableFrom(typeof(TEntity))
            && DataFilter.IsEnabled<ISoftDelete>()
        )
        {
            query = query.Where(BuildNotDeletedExpression<TEntity>());
        }

        if (
            typeof(IMultiTenant).IsAssignableFrom(typeof(TEntity))
            && DataFilter.IsEnabled<IMultiTenant>()
        )
        {
            query = query.Where(BuildTenantExpression<TEntity>(CurrentTenant.Id));
        }

        return ApplyCustomFilters(query);
    }

    /// <summary>
    /// Applies application-specific filters after the standard ABP filters.
    /// </summary>
    public virtual ISugarQueryable<TEntity> ApplyCustomFilters<TEntity>(
        ISugarQueryable<TEntity> query
    )
        where TEntity : class, IEntity
    {
        return query;
    }

    /// <summary>
    /// Builds the soft-delete predicate.
    /// </summary>
    protected virtual Expression<Func<TEntity, bool>> BuildNotDeletedExpression<TEntity>()
        where TEntity : class, IEntity
    {
        // If a database cannot translate the interface conversion, use the concrete IsDeleted
        // property or a mapped native Where condition instead (docs/sqlsugar/03-soft-delete.md §4.1).
        var parameter = Expression.Parameter(typeof(TEntity), "e");
        var body = Expression.Equal(
            Expression.Property(
                Expression.Convert(parameter, typeof(ISoftDelete)),
                nameof(ISoftDelete.IsDeleted)
            ),
            Expression.Constant(false)
        );

        return Expression.Lambda<Func<TEntity, bool>>(body, parameter);
    }

    /// <summary>
    /// Builds the current-tenant predicate.
    /// </summary>
    protected virtual Expression<Func<TEntity, bool>> BuildTenantExpression<TEntity>(Guid? tenantId)
        where TEntity : class, IEntity
    {
        var parameter = Expression.Parameter(typeof(TEntity), "e");
        var left = Expression.Property(
            Expression.Convert(parameter, typeof(IMultiTenant)),
            nameof(IMultiTenant.TenantId)
        );
        var body = Expression.Equal(left, Expression.Constant(tenantId, typeof(Guid?)));

        // Verify that the null comparison is translated to IS NULL on every target database.
        return Expression.Lambda<Func<TEntity, bool>>(body, parameter);
    }
}
