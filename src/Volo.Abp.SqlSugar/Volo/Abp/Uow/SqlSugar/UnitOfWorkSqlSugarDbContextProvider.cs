using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SqlSugar;
using Volo.Abp.Data;
using Volo.Abp.MultiTenancy;
using Volo.Abp.SqlSugar;
using Volo.Abp.SqlSugar.Clients;
using Volo.Abp.Threading;

namespace Volo.Abp.Uow.SqlSugar;

/// <summary>
/// 在当前工作单元（UOW）内创建、缓存并释放 SqlSugar 数据库上下文及其客户端。
/// </summary>
/// <typeparam name="TDbContext">数据库上下文类型，必须实现 <see cref="IAbpSqlSugarDbContext"/>。</typeparam>
/// <remarks>
/// 上下文按「上下文类型 + 连接串哈希」缓存在 UOW 中；事务按连接串哈希共享，
/// 因此不同上下文类型只要解析到同一连接串即可加入同一底层事务。
/// </remarks>
public class UnitOfWorkSqlSugarDbContextProvider<TDbContext>
    : ISqlSugarDbContextProvider<TDbContext>
    where TDbContext : class, IAbpSqlSugarDbContext
{
    private const string TransactionsNotSupportedWarningMessage =
        "Current database does not support transactions. Your database may remain in an inconsistent state in an error case.";

    /// <summary>
    /// 获取或设置当前提供程序的日志记录器。
    /// </summary>
    public ILogger<UnitOfWorkSqlSugarDbContextProvider<TDbContext>> Logger { get; set; }

    /// <summary>
    /// 当前工作单元管理器，用于获取当前 UOW 并注册数据库与事务 API。
    /// </summary>
    protected readonly IUnitOfWorkManager UnitOfWorkManager;

    /// <summary>
    /// 连接串解析器，负责按连接名与当前租户解析实际连接串。
    /// </summary>
    protected readonly IConnectionStringResolver ConnectionStringResolver;

    /// <summary>
    /// 取消令牌提供程序，用于获取当前上下文有效的取消令牌。
    /// </summary>
    protected readonly ICancellationTokenProvider CancellationTokenProvider;

    /// <summary>
    /// 当前租户访问器，用于在多租户与宿主连接串之间切换上下文。
    /// </summary>
    protected readonly ICurrentTenant CurrentTenant;

    /// <summary>
    /// SqlSugar 客户端工厂，负责按创建上下文生成独立或共享事务的客户端。
    /// </summary>
    protected readonly IAbpSqlSugarClientFactory ClientFactory;

    /// <summary>
    /// 初始化 <see cref="UnitOfWorkSqlSugarDbContextProvider{TDbContext}"/> 类的新实例。
    /// </summary>
    /// <param name="unitOfWorkManager">当前工作单元管理器。</param>
    /// <param name="connectionStringResolver">连接串解析器。</param>
    /// <param name="cancellationTokenProvider">取消令牌提供程序。</param>
    /// <param name="currentTenant">当前租户访问器。</param>
    /// <param name="clientFactory">SqlSugar 客户端工厂。</param>
    public UnitOfWorkSqlSugarDbContextProvider(
        IUnitOfWorkManager unitOfWorkManager,
        IConnectionStringResolver connectionStringResolver,
        ICancellationTokenProvider cancellationTokenProvider,
        ICurrentTenant currentTenant,
        IAbpSqlSugarClientFactory clientFactory
    )
    {
        UnitOfWorkManager = unitOfWorkManager;
        ConnectionStringResolver = connectionStringResolver;
        CancellationTokenProvider = cancellationTokenProvider;
        CurrentTenant = currentTenant;
        ClientFactory = clientFactory;

        Logger = NullLogger<UnitOfWorkSqlSugarDbContextProvider<TDbContext>>.Instance;
    }

    /// <summary>
    /// 获取当前工作单元中已缓存的上下文，若首次使用则创建并缓存。
    /// </summary>
    /// <returns>异步任务，完成后返回当前 UOW 管理的 <typeparamref name="TDbContext"/> 实例。</returns>
    /// <exception cref="AbpException">当前不存在活动工作单元时抛出。</exception>
    /// <remarks>
    /// 必须在 UOW 内调用：客户端的生命周期释放、事务提交与回滚均挂在 UOW 回调上，
    /// 脱离 UOW 创建会导致事务无人统一结算且连接无法可靠释放。
    /// </remarks>
    public virtual async Task<TDbContext> GetDbContextAsync()
    {
        var unitOfWork = UnitOfWorkManager.Current;
        if (unitOfWork == null)
        {
            throw new AbpException("A DbContext can only be created inside a unit of work!");
        }

        // 连接串名由上下文类型上的 [ConnectionStringName] 特性或 ABP 命名约定决定。
        var connectionStringName = ConnectionStringNameAttribute.GetConnStringName(
            typeof(TDbContext)
        );
        var connectionString = await ResolveConnectionStringAsync(connectionStringName);
        // 缓存键同时包含上下文类型与连接串哈希：多租户下同一 TDbContext 切换连接串时必须得到不同实例，
        // 防止不同租户误用同一上下文而串库。
        var dbContextKey = GetDatabaseApiKey(typeof(TDbContext), connectionString);

        var databaseApi = unitOfWork.FindDatabaseApi(dbContextKey) as SqlSugarDatabaseApi;
        if (databaseApi != null)
        {
            return (TDbContext)databaseApi.DbContext;
        }

        var dbContext = unitOfWork.ServiceProvider.GetRequiredService<TDbContext>();
        var creationContext = new SqlSugarDbContextCreationContext(
            connectionStringName,
            connectionString,
            dbContext.ConfigId
        );

        // 通过 AsyncLocal 作用域向客户端工厂与 OnClientCreated 传递创建参数，离开作用域自动还原以避免嵌套创建串上下文。
        using (SqlSugarDbContextCreationContext.Use(creationContext))
        {
            if (unitOfWork.Options.IsTransactional)
            {
                await CreateWithTransactionAsync(
                    unitOfWork,
                    dbContext,
                    creationContext,
                    connectionString
                );
            }
            else
            {
                // 非事务 UOW 不开启共享事务，仅创建使用独立连接的客户端，一致性由调用方自行承担。
                SetDbContextClient(
                    dbContext,
                    await ClientFactory.CreateAsync(creationContext, dbContext)
                );
            }

            var client = dbContext.Client;
            // 先注册生命周期清理委托，保证后续设置超时或登记 DatabaseApi 失败时客户端也能被释放。
            var disposeClient = RegisterClientLifetime(unitOfWork, client);

            try
            {
                SetCommandTimeout(unitOfWork, client);
                unitOfWork.AddDatabaseApi(dbContextKey, new SqlSugarDatabaseApi(dbContext));
            }
            catch
            {
                disposeClient();
                throw;
            }

            return dbContext;
        }
    }

    /// <summary>
    /// 在事务性 UOW 中创建客户端：按连接串开启新事务作为属主，或加入相同连接串下已存在的共享事务。
    /// </summary>
    /// <param name="unitOfWork">当前工作单元。</param>
    /// <param name="dbContext">待初始化客户端的数据库上下文。</param>
    /// <param name="creationContext">SqlSugar 上下文创建参数，共享事务时会写入已有连接与事务。</param>
    /// <param name="connectionString">解析后的连接串，用于计算共享事务键。</param>
    /// <exception cref="AbpException">共享事务缺少底层连接、共享连接未打开，或开启事务后底层事务对象为空时抛出。</exception>
    /// <remarks>
    /// 事务 API 的键只由连接串哈希决定，与 <typeparamref name="TDbContext"/> 类型无关，
    /// 因此同一 UOW 内解析到同一连接串的不同上下文可共享同一底层事务。
    /// </remarks>
    protected virtual async Task CreateWithTransactionAsync(
        IUnitOfWork unitOfWork,
        TDbContext dbContext,
        SqlSugarDbContextCreationContext creationContext,
        string connectionString
    )
    {
        var transactionApiKey = GetTransactionApiKey(connectionString);
        var activeTransaction =
            unitOfWork.FindTransactionApi(transactionApiKey) as SqlSugarTransactionApi;

        if (activeTransaction == null)
        {
            // 当前连接串尚无事务：本客户端作为属主开启底层事务并登记 SqlSugarTransactionApi。
            var client = await ClientFactory.CreateAsync(creationContext, dbContext);
            SetDbContextClient(dbContext, client);

            try
            {
                if (client.Ado.Connection.State != ConnectionState.Open)
                {
                    client.Open();
                }

                GetCancellationToken().ThrowIfCancellationRequested();

                if (unitOfWork.Options.IsolationLevel.HasValue)
                {
                    await client.Ado.BeginTranAsync(unitOfWork.Options.IsolationLevel.Value);
                }
                else
                {
                    await client.Ado.BeginTranAsync();
                }
            }
            catch (Exception exception)
                when (exception is InvalidOperationException || exception is NotSupportedException)
            {
                // 数据库或驱动不支持事务时降级为非事务执行并记录警告，保留已创建的客户端供后续读写。
                Logger.LogWarning(TransactionsNotSupportedWarningMessage);
                return;
            }
            catch
            {
                DisposeClient(client);
                throw;
            }

            var transaction =
                client.Ado.Transaction
                ?? throw new AbpException(
                    $"SqlSugar did not create a transaction for connection string name '{creationContext.ConnectionStringName}'."
                );

            try
            {
                unitOfWork.AddTransactionApi(
                    transactionApiKey,
                    new SqlSugarTransactionApi(transaction, client, connectionString)
                );
            }
            catch
            {
                // 登记事务 API 失败时立即释放事务与客户端，避免占用未纳入 UOW 管理的资源。
                transaction.Dispose();
                DisposeClient(client);
                throw;
            }

            return;
        }

        // 当前连接串已有事务：校验共享连接可用后，让新客户端复用同一连接与同一事务对象。
        var existingConnection =
            activeTransaction.Transaction.Connection
            ?? throw new AbpException(
                $"The shared SqlSugar transaction for connection string name '{creationContext.ConnectionStringName}' has no connection."
            );

        if (existingConnection.State != ConnectionState.Open)
        {
            throw new AbpException(
                $"The shared SqlSugar connection for connection string name '{creationContext.ConnectionStringName}' is not open."
            );
        }

        creationContext.ExistingConnection = existingConnection;
        creationContext.ExistingTransaction = activeTransaction.Transaction;

        try
        {
            var client = await ClientFactory.CreateAsync(creationContext, dbContext);
            SetDbContextClient(dbContext, client);
            // 记录为参与方客户端；其提交边界归属主客户端，不能在自身客户端上单独提交或回滚共享事务。
            activeTransaction.AttendedClients.Add(client);
        }
        catch (Exception exception)
            when (exception is InvalidOperationException || exception is NotSupportedException)
        {
            // 参与共享事务失败（如提供程序不支持外部事务绑定）时清除共享引用，回退为独立客户端并降级为无共享事务执行。
            Logger.LogWarning(TransactionsNotSupportedWarningMessage);

            creationContext.ExistingConnection = null;
            creationContext.ExistingTransaction = null;

            var client = await ClientFactory.CreateAsync(creationContext, dbContext);
            SetDbContextClient(dbContext, client);
        }
    }

    /// <summary>
    /// 生成按上下文类型与连接串缓存数据库上下文的键。
    /// </summary>
    /// <param name="dbContextType">数据库上下文类型。</param>
    /// <param name="connectionString">连接串，为 <c>null</c> 时按空字符串参与哈希计算。</param>
    /// <returns>由类型全名与连接串 SHA-256 哈希拼接而成的缓存键。</returns>
    protected virtual string GetDatabaseApiKey(Type dbContextType, string? connectionString)
    {
        return $"{dbContextType.FullName}_{(connectionString ?? string.Empty).ToSha256()}";
    }

    /// <summary>
    /// 生成按连接串共享事务的键。
    /// </summary>
    /// <param name="connectionString">连接串，为 <c>null</c> 时按空字符串参与哈希计算。</param>
    /// <returns>带 <c>SqlSugar_</c> 前缀与连接串 SHA-256 哈希的事务 API 键。</returns>
    protected virtual string GetTransactionApiKey(string? connectionString)
    {
        return $"SqlSugar_{(connectionString ?? string.Empty).ToSha256()}";
    }

    /// <summary>
    /// 解析指定名称的连接串；标记 <see cref="IgnoreMultiTenancyAttribute"/> 的上下文强制使用宿主连接串。
    /// </summary>
    /// <param name="connectionStringName">连接串名称。</param>
    /// <returns>异步任务，完成后返回解析后的连接串。</returns>
    /// <remarks>
    /// 连接串解析器会结合 <see cref="ICurrentTenant"/> 解析租户专属连接串；
    /// 对忽略多租户的上下文临时将当前租户切换为 <c>null</c>，避免误连到当前租户数据库。
    /// </remarks>
    protected virtual async Task<string> ResolveConnectionStringAsync(string connectionStringName)
    {
        if (typeof(TDbContext).IsDefined(typeof(IgnoreMultiTenancyAttribute), false))
        {
            using (CurrentTenant.Change(null))
            {
                return await ConnectionStringResolver.ResolveAsync(connectionStringName);
            }
        }

        return await ConnectionStringResolver.ResolveAsync(connectionStringName);
    }

    /// <summary>
    /// 通过 ABP 基类公开的内部赋值入口为上下文设置 SqlSugar 客户端。
    /// </summary>
    /// <param name="dbContext">目标数据库上下文。</param>
    /// <param name="client">待设置的 SqlSugar 客户端。</param>
    /// <exception cref="AbpException"><typeparamref name="TDbContext"/> 未继承 <see cref="AbpSqlSugarDbContext"/> 时抛出。</exception>
    protected virtual void SetDbContextClient(TDbContext dbContext, SqlSugarClient client)
    {
        if (dbContext is not AbpSqlSugarDbContext abpSqlSugarDbContext)
        {
            throw new AbpException(
                $"{typeof(TDbContext).FullName} must inherit from {nameof(AbpSqlSugarDbContext)} so that its SqlSugar client can be initialized."
            );
        }

        abpSqlSugarDbContext.Client = client;
    }

    /// <summary>
    /// 将 UOW 超时时间应用到 SqlSugar 客户端命令超时。
    /// </summary>
    /// <param name="unitOfWork">当前工作单元。</param>
    /// <param name="client">目标 SqlSugar 客户端。</param>
    /// <remarks>
    /// UOW 超时单位为毫秒，而 SqlSugar 的 <c>CommandTimeOut</c> 单位为秒，整数除法向下取整会截断不足一秒的零头。
    /// </remarks>
    protected virtual void SetCommandTimeout(IUnitOfWork unitOfWork, SqlSugarClient client)
    {
        if (unitOfWork.Options.Timeout.HasValue)
        {
            client.Ado.CommandTimeOut = unitOfWork.Options.Timeout.Value / 1000;
        }
    }

    /// <summary>
    /// 为客户端注册幂等清理逻辑，同时覆盖 UOW 正常完成与回滚或异常后的释放路径。
    /// </summary>
    /// <param name="unitOfWork">当前工作单元。</param>
    /// <param name="client">待管理生命周期的 SqlSugar 客户端。</param>
    /// <returns>可重复调用但仅首次生效的客户端释放委托。</returns>
    /// <remarks>
    /// 共享事务下多个上下文可能各自持有客户端包装但共用连接，必须保证每个客户端只被释放一次；
    /// 同时不能依赖 UOW 的 <c>SaveChanges</c>，故在 <c>OnCompleted</c> 与 <c>Disposed</c> 两处兜底释放。
    /// </remarks>
    protected virtual Action RegisterClientLifetime(IUnitOfWork unitOfWork, SqlSugarClient client)
    {
        var isDisposed = false;

        void DisposeClientOnce()
        {
            if (isDisposed)
            {
                return;
            }

            isDisposed = true;
            DisposeClient(client);
        }

        unitOfWork.OnCompleted(() =>
        {
            DisposeClientOnce();
            return Task.CompletedTask;
        });
        unitOfWork.Disposed += (_, _) => DisposeClientOnce();

        return DisposeClientOnce;
    }

    /// <summary>
    /// 关闭并释放指定的 SqlSugar 客户端。
    /// </summary>
    /// <param name="client">待释放的 SqlSugar 客户端。</param>
    protected virtual void DisposeClient(SqlSugarClient client)
    {
        try
        {
            client.Close();
        }
        finally
        {
            client.Dispose();
        }
    }

    /// <summary>
    /// 获取有效的取消令牌：优先使用传入令牌，否则回退到当前上下文提供程序的令牌。
    /// </summary>
    /// <param name="preferredValue">优先使用的取消令牌。</param>
    /// <returns>合并回退逻辑后的有效取消令牌。</returns>
    protected virtual CancellationToken GetCancellationToken(
        CancellationToken preferredValue = default
    )
    {
        return CancellationTokenProvider.FallbackToProvider(preferredValue);
    }
}
