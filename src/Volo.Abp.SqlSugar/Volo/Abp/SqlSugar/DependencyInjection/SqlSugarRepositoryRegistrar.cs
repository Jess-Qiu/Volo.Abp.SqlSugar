using System;
using System.Collections.Generic;
using System.Linq;
using SqlSugar;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Domain.Repositories.SqlSugar;

namespace Volo.Abp.SqlSugar.DependencyInjection;

/// <summary>
/// 为数据库上下文注册约定式 SqlSugar 仓储。
/// </summary>
public class SqlSugarRepositoryRegistrar
    : RepositoryRegistrarBase<AbpSqlSugarDbContextRegistrationOptions>
{
    /// <summary>
    /// 初始化 <see cref="SqlSugarRepositoryRegistrar"/> 的新实例。
    /// </summary>
    /// <param name="options">数据库上下文注册选项。</param>
    public SqlSugarRepositoryRegistrar(AbpSqlSugarDbContextRegistrationOptions options)
        : base(options) { }

    /// <inheritdoc />
    protected override IEnumerable<Type> GetEntityTypes(Type dbContextType)
    {
        var getEntityTypesMethod = dbContextType.GetMethod(
            nameof(IAbpSqlSugarDbContext.GetEntityTypes)
        );

        // 基类默认实现仅扫描特性，无需实例化上下文即可执行；子类可能重写为跨程序集显式列表，
        // 仅在具有公共无参构造函数（不依赖 DI、无副作用）时才允许实例化调用，
        // 注册阶段严禁解析 UOW 或创建 SqlSugar 客户端。
        if (
            getEntityTypesMethod?.DeclaringType != typeof(AbpSqlSugarDbContext)
            && dbContextType.GetConstructor(Type.EmptyTypes) != null
            && Activator.CreateInstance(dbContextType) is IAbpSqlSugarDbContext dbContext
        )
        {
            return dbContext.GetEntityTypes();
        }

        return ScanEntityTypes(dbContextType);
    }

    /// <summary>
    /// 在不实例化数据库上下文的前提下，按默认约定扫描实体类型。
    /// </summary>
    /// <param name="dbContextType">数据库上下文类型，用于定位所在程序集。</param>
    /// <returns>程序集中同时实现 <see cref="IEntity"/> 且标注 <see cref="SugarTable"/> 的非抽象类集合。</returns>
    protected virtual IEnumerable<Type> ScanEntityTypes(Type dbContextType)
    {
        return dbContextType
            .Assembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract)
            .Where(t => typeof(IEntity).IsAssignableFrom(t))
            .Where(t => t.IsDefined(typeof(SugarTable), inherit: true))
            .ToArray();
    }

    /// <inheritdoc />
    protected override Type GetRepositoryType(Type dbContextType, Type entityType)
    {
        return typeof(SqlSugarRepository<,>).MakeGenericType(dbContextType, entityType);
    }

    /// <inheritdoc />
    protected override Type GetRepositoryType(
        Type dbContextType,
        Type entityType,
        Type primaryKeyType
    )
    {
        return typeof(SqlSugarRepository<,,>).MakeGenericType(
            dbContextType,
            entityType,
            primaryKeyType
        );
    }
}
