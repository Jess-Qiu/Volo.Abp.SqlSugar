using System;
using System.Collections.Generic;
using System.Linq;
using SqlSugar;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Domain.Repositories.SqlSugar;

namespace Volo.Abp.SqlSugar.DependencyInjection;

/// <summary>
/// Registers conventional SqlSugar repositories for a database context.
/// </summary>
public class SqlSugarRepositoryRegistrar
    : RepositoryRegistrarBase<AbpSqlSugarDbContextRegistrationOptions>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SqlSugarRepositoryRegistrar"/> class.
    /// </summary>
    public SqlSugarRepositoryRegistrar(AbpSqlSugarDbContextRegistrationOptions options)
        : base(options) { }

    /// <inheritdoc />
    protected override IEnumerable<Type> GetEntityTypes(Type dbContextType)
    {
        var getEntityTypesMethod = dbContextType.GetMethod(
            nameof(IAbpSqlSugarDbContext.GetEntityTypes)
        );

        // The base implementation only scans attributes, so it can be evaluated without constructing
        // the context. An override may return an explicit, cross-assembly entity list; invoke that
        // override only when a public parameterless constructor makes construction side-effect free
        // with respect to DI. Registration must never request a UOW or create a SqlSugarClient.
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
    /// Applies the default entity discovery convention without constructing a database context.
    /// </summary>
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
