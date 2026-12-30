using System;
using System.Threading.Tasks;
using SqlSugar;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories.SqlSugar;

namespace Volo.Abp.Domain.Repositories;

/// <summary>
/// Exposes SqlSugar-native APIs from ABP repository references.
/// </summary>
public static class SqlSugarRepositoryExtensions
{
    /// <summary>
    /// Casts a repository to its SqlSugar-specific contract.
    /// </summary>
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
    /// Gets a native SqlSugar query with ABP data filters applied.
    /// </summary>
    public static Task<ISugarQueryable<TEntity>> GetSugarQueryableAsync<TEntity>(
        this IReadOnlyBasicRepository<TEntity> repository
    )
        where TEntity : class, IEntity
    {
        return repository.ToSqlSugarRepository().GetSugarQueryableAsync();
    }

    /// <summary>
    /// Gets the SqlSugar client owned by the current unit of work.
    /// </summary>
    public static Task<ISqlSugarClient> GetSqlSugarClientAsync<TEntity>(
        this IReadOnlyBasicRepository<TEntity> repository
    )
        where TEntity : class, IEntity
    {
        return repository.ToSqlSugarRepository().GetClientAsync();
    }
}
