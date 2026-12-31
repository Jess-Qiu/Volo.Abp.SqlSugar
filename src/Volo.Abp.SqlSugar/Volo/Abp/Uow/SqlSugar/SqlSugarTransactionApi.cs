using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using SqlSugar;

namespace Volo.Abp.Uow.SqlSugar;

/// <summary>
/// 将 SqlSugar 底层事务桥接到 ABP 工作单元（UOW）中。
/// 只有由 <see cref="StarterClient"/> 代表的属主可结算事务；
/// <see cref="AttendedClients"/> 中的参与方客户端绝不能调用 <c>CommitTran</c> 或 <c>RollbackTran</c>。
/// </summary>
/// <remarks>
/// 所有参与方复用同一个底层 <see cref="Transaction"/>，因此提交或回滚只需作用于该底层事务一次，
/// 无需也不允许由各参与方分别结算。
/// </remarks>
public class SqlSugarTransactionApi : ITransactionApi, ISupportsRollback
{
    /// <summary>
    /// 获取底层共享的数据库事务。
    /// </summary>
    public IDbTransaction Transaction { get; }

    /// <summary>
    /// 获取开启并拥有该事务的属主 SqlSugar 客户端。
    /// </summary>
    public SqlSugarClient StarterClient { get; }

    /// <summary>
    /// 获取加入共享事务但不拥有事务的参与方客户端列表。
    /// </summary>
    /// <remarks>参与方客户端共享属主的连接与事务，其本地提交边界为空操作，释放由提供程序统一管理。</remarks>
    public List<SqlSugarClient> AttendedClients { get; } = new();

    /// <summary>
    /// 获取与该事务关联的连接串。
    /// </summary>
    public string ConnectionString { get; }

    /// <summary>
    /// 初始化 <see cref="SqlSugarTransactionApi"/> 类的新实例。
    /// </summary>
    /// <param name="transaction">底层数据库事务对象。</param>
    /// <param name="starterClient">开启该事务的属主 SqlSugar 客户端。</param>
    /// <param name="connectionString">该事务关联的连接串。</param>
    public SqlSugarTransactionApi(
        IDbTransaction transaction,
        SqlSugarClient starterClient,
        string connectionString
    )
    {
        Transaction = transaction;
        StarterClient = starterClient;
        ConnectionString = connectionString;
    }

    /// <summary>
    /// 通过底层事务提交当前共享事务。
    /// </summary>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>表示异步操作的 <see cref="Task"/>，底层提交同步完成后立即返回已完成任务。</returns>
    /// <remarks>
    /// 该方法仅由 UOW 对作为属主登记的单个事务 API 调用一次；参与方客户端之所以不再执行提交（本地提交为空操作），
    /// 是因为它们复用同一 <see cref="Transaction"/>，若调用 SqlSugar 的 <c>CommitTran</c> 会提前结算整个共享事务。
    /// </remarks>
    public virtual Task CommitAsync(CancellationToken cancellationToken = default)
    {
        Transaction.Commit();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 通过底层事务回滚当前共享事务。
    /// </summary>
    /// <param name="cancellationToken">取消异步操作的令牌。</param>
    /// <returns>表示异步操作的 <see cref="Task"/>，底层回滚同步完成后立即返回已完成任务。</returns>
    /// <remarks>
    /// 属主回滚直接回滚同一个 <see cref="Transaction"/>，所有参与方在该事务内的未提交写入随之全部撤销，
    /// 因此无需遍历 <see cref="AttendedClients"/> 分别回滚；参与方自行调用 <c>RollbackTran</c> 同样会破坏共享事务边界。
    /// </remarks>
    public virtual Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        Transaction.Rollback();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 释放底层数据库事务对象；各客户端的关闭与释放由提供程序的生命周期回调负责。
    /// </summary>
    /// <remarks>
    /// 此处不能关闭或释放参与方共享的连接/客户端，否则会影响仍持有同一连接的客户端清理流程。
    /// </remarks>
    public virtual void Dispose()
    {
        Transaction.Dispose();
    }
}
