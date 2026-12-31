using System.Threading.Tasks;
using SqlSugar;
using Volo.Abp.Domain.Entities;

namespace Volo.Abp.Domain.Repositories.SqlSugar;

/// <summary>
/// 为 ABP 仓储提供 SqlSugar 原生查询与客户端访问能力的契约。
/// </summary>
/// <typeparam name="TEntity">实体类型，必须实现 <see cref="IEntity"/>。</typeparam>
public interface ISqlSugarRepository<TEntity> : IRepository<TEntity>
    where TEntity : class, IEntity
{
    /// <summary>
    /// 获取当前工作单元拥有的 SqlSugar 客户端。
    /// </summary>
    /// <returns>异步任务，完成后返回当前 UOW 管理的 <see cref="ISqlSugarClient"/>。</returns>
    /// <remarks>必须在活动工作单元内调用；返回的客户端生命周期归当前 UOW 所有，调用方不应手动释放。</remarks>
    Task<ISqlSugarClient> GetClientAsync();

    /// <summary>
    /// 获取已应用 ABP 数据过滤器（如软删除、多租户）的 SqlSugar 原生查询对象。
    /// </summary>
    /// <returns>异步任务，完成后返回已拼接启用过滤条件的 <see cref="ISugarQueryable{TEntity}"/>。</returns>
    Task<ISugarQueryable<TEntity>> GetSugarQueryableAsync();
}

/// <summary>
/// 为具有单一主键的仓储提供 SqlSugar 原生查询能力的契约。
/// </summary>
/// <typeparam name="TEntity">实体类型，必须实现 <see cref="IEntity{TKey}"/>。</typeparam>
/// <typeparam name="TKey">主键类型。</typeparam>
public interface ISqlSugarRepository<TEntity, TKey>
    : ISqlSugarRepository<TEntity>,
        IRepository<TEntity, TKey>
    where TEntity : class, IEntity<TKey> { }
