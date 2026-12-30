using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using SqlSugar;

namespace Volo.Abp.Uow.SqlSugar;

/// <summary>
/// Bridges a SqlSugar transaction to an ABP unit of work.
/// Only the transaction owner represented by <see cref="StarterClient"/> may settle
/// the transaction. Clients in <see cref="AttendedClients"/> must never call
/// CommitTran or RollbackTran on the shared transaction.
/// </summary>
public class SqlSugarTransactionApi : ITransactionApi, ISupportsRollback
{
    /// <summary>
    /// Gets the underlying database transaction.
    /// </summary>
    public IDbTransaction Transaction { get; }

    /// <summary>
    /// Gets the client that started and owns the transaction.
    /// </summary>
    public SqlSugarClient StarterClient { get; }

    /// <summary>
    /// Gets the clients that participate in the shared transaction without owning it.
    /// </summary>
    public List<SqlSugarClient> AttendedClients { get; } = new();

    /// <summary>
    /// Gets the connection string associated with the transaction.
    /// </summary>
    public string ConnectionString { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="SqlSugarTransactionApi"/> class.
    /// </summary>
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
    /// Commits the transaction through its owner. Participating clients must not
    /// call SqlSugar's CommitTran because it would settle the shared transaction early.
    /// </summary>
    public virtual Task CommitAsync(CancellationToken cancellationToken = default)
    {
        Transaction.Commit();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Rolls back the transaction through its owner. Participating clients must not
    /// call SqlSugar's RollbackTran because it would settle the shared transaction early.
    /// </summary>
    public virtual Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        Transaction.Rollback();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Disposes the underlying transaction. Client cleanup is managed by the provider.
    /// </summary>
    public virtual void Dispose()
    {
        Transaction.Dispose();
    }
}
