using System;
using System.Data;
using System.Threading;

namespace Volo.Abp.SqlSugar;

/// <summary>
/// 在创建 <c>SqlSugarClient</c> 期间，通过 AsyncLocal 传递连接信息与共享事务。
/// 与 EF Core 适配层的 <c>DbContextCreationContext</c> 同构。
/// </summary>
public class SqlSugarDbContextCreationContext
{
    private static readonly AsyncLocal<SqlSugarDbContextCreationContext?> _current = new();

    /// <summary>
    /// 获取当前异步调用链上的创建上下文，不在创建作用域内时为 <c>null</c>。
    /// </summary>
    public static SqlSugarDbContextCreationContext? Current => _current.Value;

    /// <summary>
    /// 连接串名称。
    /// </summary>
    public string ConnectionStringName { get; }

    /// <summary>
    /// 实际使用的数据库连接字符串。
    /// </summary>
    public string ConnectionString { get; }

    /// <summary>
    /// SqlSugar 配置标识，默认等于 <see cref="ConnectionStringName"/>。
    /// </summary>
    public object ConfigId { get; }

    /// <summary>
    /// 同一 UOW、同一连接串下，参与共享事务时复用的底层连接。
    /// </summary>
    public IDbConnection? ExistingConnection { get; internal set; }

    /// <summary>
    /// 同一 UOW、同一连接串下，参与共享事务时复用的事务对象。
    /// </summary>
    public IDbTransaction? ExistingTransaction { get; internal set; }

    /// <summary>
    /// 初始化 <see cref="SqlSugarDbContextCreationContext"/> 的新实例。
    /// </summary>
    /// <param name="connectionStringName">连接串名称。</param>
    /// <param name="connectionString">数据库连接字符串。</param>
    /// <param name="configId">SqlSugar 配置标识，为 <c>null</c> 时使用连接串名称。</param>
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

    /// <summary>
    /// 将指定上下文设为当前异步调用链的创建上下文。
    /// </summary>
    /// <param name="context">要生效的创建上下文。</param>
    /// <returns>用于退出作用域的释放句柄，释放时恢复先前的上下文。</returns>
    public static IDisposable Use(SqlSugarDbContextCreationContext context)
    {
        // 保存并恢复旧值以支持嵌套创建作用域，避免内层上下文泄漏到外层。
        var previousValue = _current.Value;
        _current.Value = context;
        return new DisposeAction(() => _current.Value = previousValue);
    }
}
