using System;
using System.Collections.Generic;
using SqlSugar;
using Volo.Abp.Domain.Entities;

namespace Volo.Abp.SqlSugar.DependencyInjection;

/// <summary>
/// 实体级仓储选项（对应 EF Core 适配中的 AbpEntityOptions&lt;TEntity&gt;，
/// 但 DefaultWithDetailsFunc 使用 SqlSugar 原生查询类型，不受 LINQ 白名单限制）。
/// </summary>
/// <typeparam name="TEntity">实体类型。</typeparam>
public class AbpSqlSugarEntityOptions<TEntity>
    where TEntity : IEntity
{
    /// <summary>
    /// 获取未做自定义配置的空选项实例。
    /// </summary>
    public static AbpSqlSugarEntityOptions<TEntity> Empty { get; } = new();

    /// <summary>
    /// <c>includeDetails = true</c> 时应用的默认详情加载（Includes 等）。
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

/// <summary>
/// 按实体类型存储 SqlSugar 实体级配置选项的容器。
/// </summary>
public class AbpSqlSugarOptions
{
    private readonly IDictionary<Type, object> _options = new Dictionary<Type, object>();

    /// <summary>
    /// 获取指定实体的 SqlSugar 选项。
    /// </summary>
    /// <typeparam name="TEntity">实体类型。</typeparam>
    /// <returns>已配置的实体选项；尚未配置时返回 <c>null</c>。</returns>
    public AbpSqlSugarEntityOptions<TEntity>? GetOrNull<TEntity>()
        where TEntity : IEntity
    {
        return _options.GetOrDefault(typeof(TEntity)) as AbpSqlSugarEntityOptions<TEntity>;
    }

    /// <summary>
    /// 配置指定实体的 SqlSugar 选项，同一实体类型复用同一选项实例。
    /// </summary>
    /// <typeparam name="TEntity">实体类型。</typeparam>
    /// <param name="optionsAction">实体选项配置委托。</param>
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
