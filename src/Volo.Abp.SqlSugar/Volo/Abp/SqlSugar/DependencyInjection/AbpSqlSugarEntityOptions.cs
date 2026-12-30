using System;
using System.Collections.Generic;
using SqlSugar;
using Volo.Abp.Domain.Entities;

namespace Volo.Abp.SqlSugar.DependencyInjection;

/// <summary>
/// 实体级仓储选项（对应 EF Core 适配中的 AbpEntityOptions&lt;TEntity&gt;，
/// 但 DefaultWithDetailsFunc 使用 SqlSugar 原生查询类型，不受 LINQ 白名单限制）。
/// </summary>
public class AbpSqlSugarEntityOptions<TEntity>
    where TEntity : IEntity
{
    public static AbpSqlSugarEntityOptions<TEntity> Empty { get; } = new();

    /// <summary>
    /// includeDetails = true 时应用的默认详情加载（Includes 等）。
    /// </summary>
    public Func<
        ISugarQueryable<TEntity>,
        ISugarQueryable<TEntity>
    >? DefaultWithDetailsFunc { get; set; }

    /// <summary>
    /// 批量写入与 IN 查询的分批大小，避免 SQL 参数上限。
    /// </summary>
    public int BatchSize { get; set; } = 500;
}

public class AbpSqlSugarOptions
{
    private readonly IDictionary<Type, object> _options = new Dictionary<Type, object>();

    public AbpSqlSugarEntityOptions<TEntity>? GetOrNull<TEntity>()
        where TEntity : IEntity
    {
        return _options.GetOrDefault(typeof(TEntity)) as AbpSqlSugarEntityOptions<TEntity>;
    }

    public void Entity<TEntity>(Action<AbpSqlSugarEntityOptions<TEntity>> optionsAction)
        where TEntity : IEntity
    {
        Check.NotNull(optionsAction, nameof(optionsAction));

        optionsAction(
            (
                _options.GetOrAdd(typeof(TEntity), () => new AbpSqlSugarEntityOptions<TEntity>())
                as AbpSqlSugarEntityOptions<TEntity>
            )!
        );
    }
}
