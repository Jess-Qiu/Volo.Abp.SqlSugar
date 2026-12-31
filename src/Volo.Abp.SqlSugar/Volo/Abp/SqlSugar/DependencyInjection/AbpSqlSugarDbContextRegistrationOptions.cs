using System;
using Microsoft.Extensions.DependencyInjection;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Entities;

namespace Volo.Abp.SqlSugar.DependencyInjection;

/// <summary>
/// 配置 SqlSugar 数据库上下文的仓储注册与实体级选项。
/// </summary>
public class AbpSqlSugarDbContextRegistrationOptions : AbpCommonDbContextRegistrationOptions
{
    /// <summary>
    /// 初始化 <see cref="AbpSqlSugarDbContextRegistrationOptions"/> 的新实例。
    /// </summary>
    /// <param name="originalDbContextType">原始数据库上下文类型。</param>
    /// <param name="services">应用服务集合。</param>
    public AbpSqlSugarDbContextRegistrationOptions(
        Type originalDbContextType,
        IServiceCollection services
    )
        : base(originalDbContextType, services) { }

    /// <summary>
    /// 配置指定实体的 SqlSugar 专属选项。
    /// </summary>
    /// <typeparam name="TEntity">实体类型。</typeparam>
    /// <param name="optionsAction">实体选项配置委托。</param>
    public void Entity<TEntity>(Action<AbpSqlSugarEntityOptions<TEntity>> optionsAction)
        where TEntity : IEntity
    {
        Services.Configure<AbpSqlSugarOptions>(options => options.Entity(optionsAction));
    }
}
