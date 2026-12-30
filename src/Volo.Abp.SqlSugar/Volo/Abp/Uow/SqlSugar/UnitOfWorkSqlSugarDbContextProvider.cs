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
/// Creates, caches and disposes SqlSugar contexts within the current unit of work.
/// </summary>
public class UnitOfWorkSqlSugarDbContextProvider<TDbContext>
    : ISqlSugarDbContextProvider<TDbContext>
    where TDbContext : class, IAbpSqlSugarDbContext
{
    private const string TransactionsNotSupportedWarningMessage =
        "Current database does not support transactions. Your database may remain in an inconsistent state in an error case.";

    /// <summary>
    /// Gets or sets the provider logger.
    /// </summary>
    public ILogger<UnitOfWorkSqlSugarDbContextProvider<TDbContext>> Logger { get; set; }

    protected readonly IUnitOfWorkManager UnitOfWorkManager;
    protected readonly IConnectionStringResolver ConnectionStringResolver;
    protected readonly ICancellationTokenProvider CancellationTokenProvider;
    protected readonly ICurrentTenant CurrentTenant;
    protected readonly IAbpSqlSugarClientFactory ClientFactory;

    /// <summary>
    /// Initializes a new instance of the provider.
    /// </summary>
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
    /// Gets the context cached in the current unit of work, or creates it on first use.
    /// </summary>
    public virtual async Task<TDbContext> GetDbContextAsync()
    {
        var unitOfWork = UnitOfWorkManager.Current;
        if (unitOfWork == null)
        {
            throw new AbpException("A DbContext can only be created inside a unit of work!");
        }

        var connectionStringName = ConnectionStringNameAttribute.GetConnStringName(
            typeof(TDbContext)
        );
        var connectionString = await ResolveConnectionStringAsync(connectionStringName);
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
                SetDbContextClient(
                    dbContext,
                    await ClientFactory.CreateAsync(creationContext, dbContext)
                );
            }

            var client = dbContext.Client;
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
    /// Creates a client that starts a new transaction or participates in the active
    /// transaction associated with the same connection string.
    /// </summary>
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
                transaction.Dispose();
                DisposeClient(client);
                throw;
            }

            return;
        }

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
            activeTransaction.AttendedClients.Add(client);
        }
        catch (Exception exception)
            when (exception is InvalidOperationException || exception is NotSupportedException)
        {
            Logger.LogWarning(TransactionsNotSupportedWarningMessage);

            creationContext.ExistingConnection = null;
            creationContext.ExistingTransaction = null;

            var client = await ClientFactory.CreateAsync(creationContext, dbContext);
            SetDbContextClient(dbContext, client);
        }
    }

    /// <summary>
    /// Builds the key used to cache a context by context type and connection string.
    /// </summary>
    protected virtual string GetDatabaseApiKey(Type dbContextType, string? connectionString)
    {
        return $"{dbContextType.FullName}_{(connectionString ?? string.Empty).ToSha256()}";
    }

    /// <summary>
    /// Builds the key used to share a transaction by connection string.
    /// </summary>
    protected virtual string GetTransactionApiKey(string? connectionString)
    {
        return $"SqlSugar_{(connectionString ?? string.Empty).ToSha256()}";
    }

    /// <summary>
    /// Resolves a connection string, using the host connection for contexts marked
    /// with <see cref="IgnoreMultiTenancyAttribute"/>.
    /// </summary>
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
    /// Assigns the client through the internal setter exposed by the ABP base context.
    /// </summary>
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
    /// Applies the unit of work timeout, converting milliseconds to seconds.
    /// </summary>
    protected virtual void SetCommandTimeout(IUnitOfWork unitOfWork, SqlSugarClient client)
    {
        if (unitOfWork.Options.Timeout.HasValue)
        {
            client.Ado.CommandTimeOut = unitOfWork.Options.Timeout.Value / 1000;
        }
    }

    /// <summary>
    /// Registers idempotent client cleanup for both successful completion and disposal
    /// after a rollback or another unit-of-work failure.
    /// </summary>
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
    /// Closes and disposes a client.
    /// </summary>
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
    /// Gets the effective cancellation token.
    /// </summary>
    protected virtual CancellationToken GetCancellationToken(
        CancellationToken preferredValue = default
    )
    {
        return CancellationTokenProvider.FallbackToProvider(preferredValue);
    }
}
