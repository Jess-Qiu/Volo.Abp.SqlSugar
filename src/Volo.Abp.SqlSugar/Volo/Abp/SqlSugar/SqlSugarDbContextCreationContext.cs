using System;
using System.Data;
using System.Threading;

namespace Volo.Abp.SqlSugar;

/// <summary>
/// 在创建 <see cref="SqlSugarClient"/> 期间，通过 AsyncLocal 传递连接信息与共享事务。
/// 与 EF Core 适配层的 DbContextCreationContext 同构。
/// </summary>
public class SqlSugarDbContextCreationContext
{
    private static readonly AsyncLocal<SqlSugarDbContextCreationContext?> _current = new();

    public static SqlSugarDbContextCreationContext? Current => _current.Value;

    public string ConnectionStringName { get; }

    public string ConnectionString { get; }

    public object ConfigId { get; }

    /// <summary>
    /// 同一 UOW、同一连接串下，参与共享事务时复用的底层连接。
    /// </summary>
    public IDbConnection? ExistingConnection { get; internal set; }

    /// <summary>
    /// 同一 UOW、同一连接串下，参与共享事务时复用的事务对象。
    /// </summary>
    public IDbTransaction? ExistingTransaction { get; internal set; }

    public SqlSugarDbContextCreationContext(
        string connectionStringName,
        string connectionString,
        object? configId = null
    )
    {
        ConnectionStringName = connectionStringName;
        ConnectionString = connectionString;
        ConfigId = configId ?? connectionStringName;
    }

    public static IDisposable Use(SqlSugarDbContextCreationContext context)
    {
        var previousValue = _current.Value;
        _current.Value = context;
        return new DisposeAction(() => _current.Value = previousValue);
    }
}
