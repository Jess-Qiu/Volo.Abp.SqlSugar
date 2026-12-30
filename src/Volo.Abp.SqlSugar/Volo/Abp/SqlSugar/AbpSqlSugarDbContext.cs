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

    public virtual string ConnectionStringName =>
        ConnectionStringNameAttribute.GetConnStringName(GetType());

    public virtual object ConfigId => ConnectionStringName;

    public abstract DbType DbType { get; }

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

    public virtual void ConfigureConnection(ConnectionConfig config)
    {
        // 过滤条件由适配层显式拼接，禁止 SqlSugar 在 UPDATE/DELETE 上隐式附加全局过滤器，
        // 详见 docs/sqlsugar/03-soft-delete.md。
        config.MoreSettings.IsAutoUpdateQueryFilter = false;
        config.MoreSettings.IsAutoDeleteQueryFilter = false;
    }

    public virtual void OnClientCreated(SqlSugarClient client) { }
}
