using System;
using System.Threading.Tasks;
using SqlSugar;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories.SqlSugar;

namespace Volo.Abp.Domain.Repositories;

/// <summary>
/// 提供从 ABP 仓储引用直接获取 SqlSugar 原生能力的扩展方法。
/// </summary>
public static class SqlSugarRepositoryExtensions
{
    /// <summary>
    /// 将仓储引用转换为 SqlSugar 专用仓储契约。
    /// </summary>
    /// <typeparam name="TEntity">实体类型，必须实现 <see cref="IEntity"/>。</typeparam>
    /// <param name="repository">要转换的只读基础仓储引用。</param>
    /// <returns>实现了 <see cref="ISqlSugarRepository{TEntity}"/> 的仓储实例。</returns>
    /// <exception cref="ArgumentException">仓储未实现 <see cref="ISqlSugarRepository{TEntity}"/> 时抛出。</exception>
    public static ISqlSugarRepository<TEntity> ToSqlSugarRepository<TEntity>(
        this IReadOnlyBasicRepository<TEntity> repository
    )
        where TEntity : class, IEntity
    {
        if (repository is ISqlSugarRepository<TEntity> sqlSugarRepository)
        {
            return sqlSugarRepository;
        }

        throw new ArgumentException(
            "Given repository does not implement "
                + typeof(ISqlSugarRepository<TEntity>).AssemblyQualifiedName,
            nameof(repository)
        );
    }

    /// <summary>
    /// 获取已应用 ABP 数据过滤器的 SqlSugar 原生查询对象。
    /// </summary>
    /// <typeparam name="TEntity">实体类型，必须实现 <see cref="IEntity"/>。</typeparam>
    /// <param name="repository">目标只读基础仓储引用。</param>
    /// <returns>异步任务，完成后返回已拼接过滤条件的 <see cref="ISugarQueryable{TEntity}"/>。</returns>
    /// <exception cref="ArgumentException">仓储未实现 <see cref="ISqlSugarRepository{TEntity}"/> 时抛出。</exception>
    public static Task<ISugarQueryable<TEntity>> GetSugarQueryableAsync<TEntity>(
        this IReadOnlyBasicRepository<TEntity> repository
    )
        where TEntity : class, IEntity
    {
        return repository.ToSqlSugarRepository().GetSugarQueryableAsync();
    }

    /// <summary>
    /// 获取当前工作单元拥有的 SqlSugar 客户端。
    /// </summary>
    /// <typeparam name="TEntity">实体类型，必须实现 <see cref="IEntity"/>。</typeparam>
    /// <param name="repository">目标只读基础仓储引用。</param>
    /// <returns>异步任务，完成后返回当前 UOW 管理的 <see cref="ISqlSugarClient"/>。</returns>
    /// <exception cref="ArgumentException">仓储未实现 <see cref="ISqlSugarRepository{TEntity}"/> 时抛出。</exception>
    public static Task<ISqlSugarClient> GetSqlSugarClientAsync<TEntity>(
        this IReadOnlyBasicRepository<TEntity> repository
    )
        where TEntity : class, IEntity
    {
        return repository.ToSqlSugarRepository().GetClientAsync();
    }
}
