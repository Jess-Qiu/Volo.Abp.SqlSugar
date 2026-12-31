using System;
using System.Collections.Generic;
using System.Linq;
using SqlSugar;
using Volo.Abp.Data;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Entities;

namespace Volo.Abp.SqlSugar;

/// <summary>
/// <see cref="IAbpSqlSugarDbContext"/> 的抽象基类。
/// 子类至少需要提供 <see cref="DbType"/> 与 <see cref="GetEntityTypes"/>。
/// </summary>
public abstract class AbpSqlSugarDbContext : IAbpSqlSugarDbContext, ITransientDependency
{
    private SqlSugarClient? _client;

    /// <summary>
    /// 获取当前工作单元内唯一的 SqlSugar 客户端。
    /// </summary>
    /// <exception cref="AbpException">客户端尚未初始化，即上下文未在单位工作（UOW）中使用时抛出。</exception>
    public SqlSugarClient Client
    {
        get =>
            _client
            ?? throw new AbpException(
                $"The SqlSugar client of {GetType().FullName} is not initialized. "
                    + "A DbContext can only be used inside a unit of work and must be resolved through ISqlSugarDbContextProvider<TDbContext>."
            );
        internal set => _client = value;
    }

    /// <inheritdoc />
    public virtual string ConnectionStringName =>
        ConnectionStringNameAttribute.GetConnStringName(GetType());

    /// <inheritdoc />
    public virtual object ConfigId => ConnectionStringName;

    /// <inheritdoc />
    public abstract DbType DbType { get; }

    /// <inheritdoc />
    public virtual IReadOnlyList<Type> GetEntityTypes()
    {
        // 默认发现策略：当前上下文程序集中同时带 [SugarTable] 与 IEntity 的类型。
        // 实体较多或跨程序集时，请在子类中覆写为显式列表。
        return GetType()
            .Assembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract)
            .Where(t => typeof(IEntity).IsAssignableFrom(t))
            .Where(t => t.IsDefined(typeof(SugarTable), inherit: true))
            .ToArray();
    }

    /// <inheritdoc />
    public virtual void ConfigureConnection(ConnectionConfig config)
    {
        // 过滤条件由适配层显式拼接，禁止 SqlSugar 在 UPDATE/DELETE 上隐式附加全局过滤器，
        // 详见 docs/features/03-soft-delete.md。
        config.MoreSettings.IsAutoUpdateQueryFilter = false;
        config.MoreSettings.IsAutoDeleteQueryFilter = false;
    }

    /// <inheritdoc />
    public virtual void OnClientCreated(SqlSugarClient client) { }
}
