using SqlSugar;
using Volo.Abp.Domain.Entities;

namespace Volo.Abp.Domain.Repositories.SqlSugar;

/// <summary>
/// 将 ABP 数据过滤器应用到 SqlSugar 查询对象。
/// </summary>
/// <remarks>
/// 不依赖 SqlSugar 全局 <c>QueryFilter</c>，而是在仓储查询构建处显式拼接 <c>Where</c>，
/// 以保证过滤开关状态与当前租户上下文在每次查询时实时生效。
/// </remarks>
public interface ISqlSugarRepositoryFilterer
{
    /// <summary>
    /// 应用当前已启用的软删除与多租户过滤器。
    /// </summary>
    /// <typeparam name="TEntity">实体类型，必须实现 <see cref="IEntity"/>。</typeparam>
    /// <param name="query">原始 SqlSugar 查询对象。</param>
    /// <returns>追加了已启用过滤条件及自定义过滤条件后的查询对象。</returns>
    ISugarQueryable<TEntity> ApplyDataFilters<TEntity>(ISugarQueryable<TEntity> query)
        where TEntity : class, IEntity;
}
