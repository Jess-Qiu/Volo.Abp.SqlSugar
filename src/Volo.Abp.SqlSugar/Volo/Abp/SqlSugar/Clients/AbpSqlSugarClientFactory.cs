using System.Threading.Tasks;
using SqlSugar;
using Volo.Abp.DependencyInjection;

namespace Volo.Abp.SqlSugar.Clients;

/// <summary>
/// Creates SqlSugar clients with either independent connections or connections and
/// transactions supplied by the current unit of work.
/// </summary>
public class AbpSqlSugarClientFactory : IAbpSqlSugarClientFactory, ITransientDependency
{
    /// <summary>
    /// Creates and configures a SqlSugar client for the specified logical context.
    /// </summary>
    public virtual Task<SqlSugarClient> CreateAsync(
        SqlSugarDbContextCreationContext creationContext,
        IAbpSqlSugarDbContext dbContext
    )
    {
        var config = new ConnectionConfig
        {
            ConfigId = creationContext.ConfigId,
            DbType = dbContext.DbType,
            ConnectionString = creationContext.ConnectionString,
            IsAutoCloseConnection = false,
            MoreSettings = new ConnMoreSettings(),
            AopEvents = new AopEvents(),
        };

        dbContext.ConfigureConnection(config);

        var client = new SqlSugarClient(config);

        if (creationContext.ExistingConnection != null)
        {
            client.Ado.Connection = creationContext.ExistingConnection;

            if (creationContext.ExistingTransaction != null)
            {
                client.Ado.Transaction = creationContext.ExistingTransaction;
                // 共享事务参与方，禁止再 BeginTran/CommitTran/RollbackTran，
                // 属集成假设需按数据库实测生成的 DbCommand 是否携带共享事务。
            }
        }

        // UOW 内读写均走主库，避免读写分离读取不到当前事务中的未提交数据。
        client.Ado.IsDisableMasterSlaveSeparation = true;

        dbContext.OnClientCreated(client);

        return Task.FromResult(client);
    }
}
