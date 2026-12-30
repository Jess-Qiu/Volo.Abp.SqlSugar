using System.Threading.Tasks;
using SqlSugar;
using Volo.Abp.Domain.Entities;

namespace Volo.Abp.Domain.Repositories.SqlSugar;

/// <summary>
/// Exposes SqlSugar-native query capabilities for an ABP repository.
/// </summary>
public interface ISqlSugarRepository<TEntity> : IRepository<TEntity>
    where TEntity : class, IEntity
{
    /// <summary>
    /// Gets the SqlSugar client owned by the current unit of work.
    /// </summary>
    Task<ISqlSugarClient> GetClientAsync();

    /// <summary>
    /// Gets a native SqlSugar query with the ABP data filters already applied.
    /// </summary>
    Task<ISugarQueryable<TEntity>> GetSugarQueryableAsync();
}

/// <summary>
/// Exposes SqlSugar-native query capabilities for a repository with a single key.
/// </summary>
public interface ISqlSugarRepository<TEntity, TKey>
    : ISqlSugarRepository<TEntity>,
        IRepository<TEntity, TKey>
    where TEntity : class, IEntity<TKey> { }
