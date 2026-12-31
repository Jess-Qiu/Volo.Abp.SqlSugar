using System;
using System.Linq.Expressions;
using SqlSugar;
using Volo.Abp.Data;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Entities;
using Volo.Abp.MultiTenancy;

namespace Volo.Abp.Domain.Repositories.SqlSugar;

/// <summary>
/// 将 ABP 软删除与多租户过滤器应用到 SqlSugar 查询。
/// </summary>
public class SqlSugarRepositoryFilterer : ISqlSugarRepositoryFilterer, ITransientDependency
{
    /// <summary>
    /// 获取 ABP 数据过滤器服务，用于判断各类过滤器当前是否启用。
    /// </summary>
    protected IDataFilter DataFilter { get; }

    /// <summary>
    /// 获取当前租户访问器，用于读取当前租户 ID。
    /// </summary>
    protected ICurrentTenant CurrentTenant { get; }

    /// <summary>
    /// 初始化 <see cref="SqlSugarRepositoryFilterer"/> 类的新实例。
    /// </summary>
    /// <param name="dataFilter">ABP 数据过滤器服务。</param>
    /// <param name="currentTenant">当前租户访问器。</param>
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
        // 仅当实体类型实现 ISoftDelete 且 ISoftDelete 过滤器未被禁用（IsEnabled 为 true）时才追加软删除条件；
        // 过滤器被显式禁用（如 IDataFilter.Disable<ISoftDelete>()）时跳过该分支，直接保留原查询条件。
        if (
            typeof(ISoftDelete).IsAssignableFrom(typeof(TEntity))
            && DataFilter.IsEnabled<ISoftDelete>()
        )
        {
            query = query.Where(BuildNotDeletedExpression<TEntity>());
        }

        // 多租户同理：实体需实现 IMultiTenant 且过滤器启用才拼接 TenantId 条件；
        // 未实现 IMultiTenant 的普通实体或非多租户实体不会进入该分支，避免访问不存在的属性。
        if (
            typeof(IMultiTenant).IsAssignableFrom(typeof(TEntity))
            && DataFilter.IsEnabled<IMultiTenant>()
        )
        {
            // CurrentTenant.Id 为 null 表示当前处于宿主上下文，表达式将匹配 TenantId 为 null 的宿主侧数据。
            query = query.Where(BuildTenantExpression<TEntity>(CurrentTenant.Id));
        }

        // 标准 ABP 过滤器拼接完毕后，最后调用虚方法扩展点追加业务自定义过滤条件。
        return ApplyCustomFilters(query);
    }

    /// <summary>
    /// 在标准 ABP 过滤器之后应用应用程序自定义过滤器。
    /// </summary>
    /// <typeparam name="TEntity">实体类型，必须实现 <see cref="IEntity"/>。</typeparam>
    /// <param name="query">已应用软删除与多租户过滤的查询对象。</param>
    /// <returns>应用自定义过滤后的查询对象；默认实现原样返回传入查询。</returns>
    /// <remarks>子类可重写此方法追加额外过滤条件，而无需改动标准软删除与多租户逻辑。</remarks>
    public virtual ISugarQueryable<TEntity> ApplyCustomFilters<TEntity>(
        ISugarQueryable<TEntity> query
    )
        where TEntity : class, IEntity
    {
        return query;
    }

    /// <summary>
    /// 构建未删除实体的软删除谓词表达式。
    /// </summary>
    /// <typeparam name="TEntity">实体类型，必须实现 <see cref="IEntity"/>。</typeparam>
    /// <returns>表示未删除条件的表达式，逻辑上等价于取 <c>IsDeleted == false</c> 的实体。</returns>
    protected virtual Expression<Func<TEntity, bool>> BuildNotDeletedExpression<TEntity>()
        where TEntity : class, IEntity
    {
        // 通过 Expression.Convert 将实体参数显式转换为 ISoftDelete 接口再取属性，兼容显式接口实现；
        // 若目标数据库无法翻译接口转换（参见 docs/sqlsugar/03-soft-delete.md §4.1），
        // 子类需重写为具体类的 IsDeleted 属性表达式或改用原生 Where 条件。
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
    /// 构建匹配当前租户 ID 的多租户谓词表达式。
    /// </summary>
    /// <typeparam name="TEntity">实体类型，必须实现 <see cref="IEntity"/>。</typeparam>
    /// <param name="tenantId">当前租户 ID；为 <c>null</c> 时匹配 <c>TenantId</c> 为 <c>null</c> 的宿主数据。</param>
    /// <returns>表示租户相等条件的表达式，逻辑上等价于比较 <c>TenantId</c> 与 <paramref name="tenantId"/> 是否相等。</returns>
    protected virtual Expression<Func<TEntity, bool>> BuildTenantExpression<TEntity>(Guid? tenantId)
        where TEntity : class, IEntity
    {
        var parameter = Expression.Parameter(typeof(TEntity), "e");
        var left = Expression.Property(
            Expression.Convert(parameter, typeof(IMultiTenant)),
            nameof(IMultiTenant.TenantId)
        );
        // 非空 Guid? 装箱后会变为 Guid，因此必须显式指定常量类型为 typeof(Guid?)，才能与 TenantId 属性类型一致。
        var body = Expression.Equal(left, Expression.Constant(tenantId, typeof(Guid?)));

        // 需保证 tenantId 为 null 时等值比较在各目标数据库上均被翻译为 IS NULL 而非 = NULL，否则宿主数据将查不出来。
        return Expression.Lambda<Func<TEntity, bool>>(body, parameter);
    }
}
