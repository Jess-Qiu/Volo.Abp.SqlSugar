using System.Threading.Tasks;
using SqlSugar;
using Volo.Abp.DependencyInjection;
using Volo.Abp.SqlSugar.Logging;

namespace Volo.Abp.SqlSugar.Clients;

/// <summary>
/// 创建 SqlSugar 客户端，支持独立连接或复用当前单位工作（UOW）提供的共享连接与事务。
/// </summary>
public class AbpSqlSugarClientFactory : IAbpSqlSugarClientFactory, ITransientDependency
{
    private readonly IAbpSqlSugarSqlLoggingInstaller? _sqlLoggingInstaller;

    /// <summary>
    /// 初始化 <see cref="AbpSqlSugarClientFactory" /> 类的新实例。
    /// </summary>
    /// <param name="sqlLoggingInstaller">SQL 日志 AOP 安装器；为空时不安装内置 SQL 日志。</param>
    public AbpSqlSugarClientFactory(IAbpSqlSugarSqlLoggingInstaller? sqlLoggingInstaller = null)
    {
        _sqlLoggingInstaller = sqlLoggingInstaller;
    }

    /// <summary>
    /// 为指定的逻辑数据库上下文创建并配置 SqlSugar 客户端。
    /// </summary>
    /// <param name="creationContext">包含连接串、配置标识及可选共享连接/事务的创建上下文。</param>
    /// <param name="dbContext">提供数据库类型与连接配置钩子的逻辑数据库上下文。</param>
    /// <returns>异步任务，完成后返回已配置的 SqlSugar 客户端。</returns>
    public virtual Task<SqlSugarClient> CreateAsync(
        SqlSugarDbContextCreationContext creationContext,
        IAbpSqlSugarDbContext dbContext
    )
    {
        // 关闭自动释放连接（IsAutoCloseConnection = false），连接生命周期交由 UOW 统一控制；
        // ConfigId 取自创建上下文，保证 SqlSugar 内部配置缓存按逻辑库正确隔离。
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

        // 存在外部连接时直接接管底层连接，使当前客户端参与外层 UOW 已开启的事务。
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

        // 在 OnClientCreated 之后追加日志回调，避免覆盖宿主在钩子里通过赋值方式配置的 AOP。
        _sqlLoggingInstaller?.Install(client.CurrentConnectionConfig);

        return Task.FromResult(client);
    }
}
