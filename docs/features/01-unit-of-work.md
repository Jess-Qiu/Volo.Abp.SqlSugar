# 01 工作单元（UOW）与事务适配

> 本篇结论：SqlSugar 适配 UOW 的方式与 `Volo.Abp.MongoDB` 完全同构——实现 `IDatabaseApi` 与 `ITransactionApi` 两个桥接类型，并提供一个 `UnitOfWorkSqlSugarDbContextProvider<TDbContext>` 负责 client 的创建、缓存与事务编排。**不要复用** SqlSugar 自带的 `SugarUnitOfWork` / `UseTran` / `ITenant.BeginTran`，它们自带提交与释放语义，会与 ABP UOW 冲突。唯一的语义差异是：SqlSugar 没有 `SaveChanges`，所以 `SqlSugarDatabaseApi` 不实现 `ISupportsSavingChanges`。

## 1. ABP 侧契约（以源码为准）

`src/Volo.Abp.Uow/Volo/Abp/Uow/` 中数据访问层需要对接的抽象：

| 抽象 | 定义要点 | 在 UOW 中的作用 |
|---|---|---|
| `IDatabaseApi` | 空标记接口 | 以 key 缓存在 `UnitOfWork._databaseApis`，代表一个「数据库会话」 |
| `ISupportsSavingChanges` | `Task SaveChangesAsync(CancellationToken)` | `UnitOfWork.SaveChangesAsync()` 遍历所有实现该接口的 databaseApi 并调用（`UnitOfWork.cs:102-121`） |
| `ITransactionApi : IDisposable` | `Task CommitAsync(CancellationToken)` | 以 key 缓存在 `_transactionApis`，`CommitTransactionsAsync()` 统一提交 |
| `ISupportsRollback` | `Task RollbackAsync(CancellationToken)` | `UnitOfWork.RollbackAsync` 先回滚实现该接口的 databaseApi，再回滚 transactionApi（`UnitOfWork.cs:364-384`） |
| `IUnitOfWork` | `AddDatabaseApi` / `GetOrAddDatabaseApi` / `FindDatabaseApi` / `AddTransactionApi` / `FindTransactionApi` / `Options` / `ServiceProvider` / `Items` / `OnCompleted` | provider 依赖的全部宿主能力 |

`UnitOfWork.CompleteAsync()` 的顺序（`UnitOfWork.cs:128-184`）：

```text
SaveChangesAsync()
→ 循环：发布 LocalEvents / DistributedEvents（按 EventOrder 排序）→ 再次 SaveChangesAsync()
→ CommitTransactionsAsync()
→ IsCompleted = true → OnCompletedAsync()
```

参照实现：`src/Volo.Abp.MongoDB/Volo/Abp/Uow/MongoDB/MongoDbDatabaseApi.cs`（仅 `IDatabaseApi`，无 SaveChanges）、`MongoDbTransactionApi.cs`（`ITransactionApi, ISupportsRollback`）、`UnitOfWorkMongoDbContextProvider.cs`。SqlSugar 适配层与 MongoDB 同属「无 ChangeTracker」阵营，应优先参照 MongoDB 而不是 EF Core。

## 2. 接口映射

| ABP 抽象 | SqlSugar 适配类型 | 映射说明 |
|---|---|---|
| `IDatabaseApi` | `SqlSugarDatabaseApi` | 持有 `IAbpSqlSugarDbContext Context` 与 `SqlSugarClient Client` |
| `ISupportsSavingChanges` | **不实现** | SqlSugar 写操作立即执行 SQL，无待保存变更集 |
| `ITransactionApi` | `SqlSugarTransactionApi` | 持有 `IDbTransaction`（`client.Ado.Transaction`）与事务属主 client |
| `ISupportsRollback` | 同上 | `RollbackAsync` 调 `IDbTransaction.Rollback()` 或 `client.Ado.RollbackTranAsync()` |
| `IDbContextProvider<T>`（EF Core 中的角色） | `ISqlSugarDbContextProvider<TDbContext>` + `UnitOfWorkSqlSugarDbContextProvider<TDbContext>` | `GetDbContextAsync()` 返回逻辑上下文（内部携带 client） |
| `DbContextOptionsFactory`（EF Core） | `IAbpSqlSugarClientFactory` | 把「连接串 + DbType + 外部服务配置」变成 `SqlSugarClient` |
| `DbContextCreationContext`（EF Core，AsyncLocal） | `SqlSugarDbContextCreationContext` | 创建期间传递 `ConnectionStringName / ConnectionString / ConfigId / ExistingConnection / ExistingTransaction` |

## 3. 职责边界

**适配层负责**：
- 强制「只能在 UOW 内获取 client」；UOW 外抛 `AbpException("A DbContext can only be created inside a unit of work!")`，与 EF Core 文案保持一致。
  **注意（2026-12-29 实测修正）**：ABP 的仓储基类实现了 `IUnitOfWorkEnabled`，在启用 Castle/Autofac 拦截的容器中，`UnitOfWorkInterceptor` 会为**仓储方法自动开启一个 UOW**，因此「UOW 外调用仓储」在生产容器中通常**不会**抛异常（与 EF Core 适配层行为一致）。只有**直接调用 `ISqlSugarDbContextProvider<T>.GetDbContextAsync()`**（provider 不被拦截）才能观察到该异常；测试宿主要复现拦截行为，必须在 `AbpApplicationCreationOptions` 上调用 `UseAutofac()`，否则默认 MS DI 容器下拦截器不生效、仓储调用会直接抛异常。
- 以 `(DbContextType, connectionString)` 为粒度缓存 client，以 `connectionString` 为粒度共享事务。
- 根据 `unitOfWork.Options.IsTransactional` / `IsolationLevel` 决定是否及如何开启事务。
- 根据 `unitOfWork.Options.Timeout` 设置 `client.Ado.CommandTimeOut`（秒；注意 ABP `Timeout` 为毫秒，EF Core 侧用 `Database.SetCommandTimeout(TimeSpan.FromMilliseconds(...))`，此处需要换算）。
- 负责 client 的释放（UOW 完成/回滚后），并保证 `IsAutoCloseConnection=false` 时连接不会在每条 SQL 后被 SqlSugar 自动关闭。

**适配层不负责**：
- 不开启/拦截 UOW（由 `[UnitOfWork]`、`UnitOfWorkInterceptor`、`IUnitOfWorkTransactionBehaviourProvider` 决定，HTTP GET 默认非事务等规则不变）。
- 不做分布式事务：与 EF Core 适配层一致，全链路不使用 `TransactionScope`；不同连接串之间是多个本地事务顺序提交。
- 不承诺同一 UOW 被多线程并发使用（`SqlSugarClient` 非线程安全；`SqlSugarScope` 的 AsyncLocal 分派在本方案中被显式绕开，见 §6.3）。

## 4. SqlSugar 集成点（源码依据）

| 能力 | SqlSugar API | 源码位置 |
|---|---|---|
| 客户端 | `SqlSugarClient : ISqlSugarClient, IDisposable`，`SqlSugarProvider` 为实际工作类 | `SqlSugarClient.cs`、`Abstract/SugarProvider/` |
| 连接配置 | `ConnectionConfig { ConfigId, DbType, ConnectionString, IsAutoCloseConnection, ConfigureExternalServices, AopEvents, MoreSettings }` | `Entities/ConnectionConfig.cs` |
| 原生连接/事务 | `IAdo.Connection { get; set; } : IDbConnection`、`IAdo.Transaction { get; set; } : IDbTransaction` | `Interface/IAdo.cs:15-17` |
| 开启事务 | `IAdo.BeginTran()` / `BeginTran(IsolationLevel)` / `BeginTranAsync()` / `BeginTranAsync(IsolationLevel)` | `Interface/IAdo.cs:189-194` |
| 提交/回滚 | `CommitTran()` / `CommitTranAsync()` / `RollbackTran()` / `RollbackTranAsync()`；实现为 `Transaction.Commit(); Transaction = null; if (IsAutoCloseConnection) Close();` | `Abstract/AdoProvider/AdoProvider.cs:315-332` |
| 事务状态 | `IAdo.IsAnyTran()` / `IsNoTran()` | `Interface/IAdo.cs` |
| 命令超时 | `IAdo.CommandTimeOut`（秒） | `Interface/IAdo.cs` |
| 连接开关 | `ISqlSugarClient.Open()` / `Close()` / `Dispose()` | `Interface/ISqlSugarClient.cs` |
| 上下文标识 | `ISqlSugarClient.ContextID : Guid`、`CurrentConnectionConfig` | 同上 |
| 多库（可选） | `ITenant.GetConnection(configId)` / `GetConnectionScope(configId)` / `AddConnection(...)` | `Interface/ITenant.cs` |

关键结论：

1. **`IAdo.Transaction` 有公开 setter**，因此可以把「事务属主 client 的 `IDbTransaction`」直接赋给同连接串下后创建的 client，实现与 EF Core `UseTransaction` 等价的跨上下文事务共享；`IAdo.Connection` 同样有 setter，可共享底层连接。**该赋值路径属于集成假设，必须在目标数据库（SqlServer/MySQL/PG/Oracle…）上逐一实测**，验证清单见 §9。
2. `CommitTran()` 内部会把 `Transaction` 置 null 并按配置关闭连接，所以**只允许事务属主调用提交/回滚**；参与共享事务的其他 client 绝不能调用 `CommitTran/RollbackTran`，否则会把共享事务提前结算。
3. `IsAutoCloseConnection=true` 会在每次操作后关闭连接，破坏「同一 UOW 同一事务」。**UOW 内创建的 client 必须 `IsAutoCloseConnection=false`**，连接的打开与关闭由适配层管理。

## 5. 核心类型与代码骨架

### 5.1 逻辑上下文

```csharp
// 逻辑上下文不是 SqlSugarClient 本身，而是「一个 ABP 数据库上下文 = 一组实体 + 一个连接串名 + 一套配置」。
public interface IAbpSqlSugarDbContext
{
    SqlSugarClient Client { get; }          // 由 provider 注入，UOW 内唯一
    string ConnectionStringName { get; }
    object ConfigId { get; }                // 默认取 ConnectionStringName，可用于 ITenant 多库场景
    IReadOnlyList<Type> GetEntityTypes();   // 供默认仓储注册使用
}

public abstract class AbpSqlSugarDbContext : IAbpSqlSugarDbContext, ITransientDependency
{
    public SqlSugarClient Client { get; internal set; } = default!;
    public virtual string ConnectionStringName =>
        ConnectionStringNameAttribute.GetConnStringName(GetType());
    public virtual object ConfigId => ConnectionStringName;
    public abstract DbType DbType { get; }   // SqlSugar 必须显式指定数据库类型
    public abstract IReadOnlyList<Type> GetEntityTypes();
    // 可选钩子：配置 AOP、ConfigureExternalServices、MoreSettings、全局过滤器等
    public virtual void ConfigureConnection(ConnectionConfig config) { }
    public virtual void OnClientCreated(SqlSugarClient client) { }
}
```

> 说明：EF Core 用 `DbSet<>` 属性发现实体，SqlSugar 没有等价物。建议默认实现为「扫描指定程序集中同时带 `[SugarTable]`（或显式注册）与 `IEntity` 的类型」，并允许 `GetEntityTypes()` 覆写为显式列表，避免全程序集扫描带来的意外注册。

### 5.2 DatabaseApi / TransactionApi

```csharp
public class SqlSugarDatabaseApi : IDatabaseApi
{
    public IAbpSqlSugarDbContext DbContext { get; }
    public SqlSugarDatabaseApi(IAbpSqlSugarDbContext dbContext) => DbContext = dbContext;
    // 故意不实现 ISupportsSavingChanges：写操作已即时执行 SQL。
}

public class SqlSugarTransactionApi : ITransactionApi, ISupportsRollback
{
    public IDbTransaction Transaction { get; }
    public SqlSugarClient StarterClient { get; }                 // 事务属主，唯一能提交/回滚
    public List<SqlSugarClient> AttendedClients { get; } = new(); // 共享该事务的其他 client
    public string ConnectionString { get; }

    public Task CommitAsync(CancellationToken cancellationToken = default)
    {
        Transaction.Commit();       // 或 StarterClient.Ado.CommitTran()，二选一，禁止混用
        return Task.CompletedTask;
    }

    public Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        Transaction.Rollback();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        Transaction.Dispose();
        // client 的 Close/Dispose 由 provider 在 UOW 完成/回滚后统一处理
    }
}
```

> 若目标驱动为 `DbTransaction`（.NET Standard 2.1 下 SqlSugar 的 `CommitTranAsync` 会强转 `DbTransaction` 调 `CommitAsync`），可直接用 `StarterClient.Ado.CommitTranAsync()`；但共享事务场景下直接使用 `IDbTransaction.Commit()/Rollback()` 更可控，避免 SqlSugar 把 `Transaction` 置 null 后影响其他共享方的状态判断。两种写法选其一，写入代码注释并在集成测试中锁定。

### 5.3 Provider（UOW 集成的核心）

```csharp
public class UnitOfWorkSqlSugarDbContextProvider<TDbContext> : ISqlSugarDbContextProvider<TDbContext>
    where TDbContext : class, IAbpSqlSugarDbContext
{
    // 依赖：IUnitOfWorkManager、IConnectionStringResolver、ICancellationTokenProvider、
    //       ICurrentTenant、IAbpSqlSugarClientFactory（与 EF Core 版一一对应）

    public virtual async Task<TDbContext> GetDbContextAsync()
    {
        var uow = UnitOfWorkManager.Current
            ?? throw new AbpException("A DbContext can only be created inside a unit of work!");

        var connectionStringName = ConnectionStringNameAttribute.GetConnStringName(typeof(TDbContext));
        var connectionString = await ResolveConnectionStringAsync(connectionStringName); // 处理 [IgnoreMultiTenancy]

        var dbKey = $"{typeof(TDbContext).FullName}_{(connectionString ?? string.Empty).ToSha256()}";
        var databaseApi = uow.FindDatabaseApi(dbKey) as SqlSugarDatabaseApi;
        if (databaseApi != null)
        {
            return (TDbContext)databaseApi.DbContext;
        }

        var creationContext = new SqlSugarDbContextCreationContext(connectionStringName, connectionString);
        using (SqlSugarDbContextCreationContext.Use(creationContext))   // AsyncLocal
        {
            var dbContext = uow.ServiceProvider.GetRequiredService<TDbContext>();
            if (uow.Options.IsTransactional)
            {
                await CreateWithTransactionAsync(uow, dbContext, connectionString);
            }
            else
            {
                dbContext.Client = await ClientFactory.CreateAsync(creationContext, dbContext);
            }

            if (uow.Options.Timeout.HasValue)
            {
                dbContext.Client.Ado.CommandTimeOut = (int)(uow.Options.Timeout.Value / 1000);
            }

            uow.AddDatabaseApi(dbKey, new SqlSugarDatabaseApi(dbContext));
            uow.OnCompleted(() => { dbContext.Client.Dispose(); return Task.CompletedTask; }); // 统一释放
            return dbContext;
        }
    }

    protected virtual async Task CreateWithTransactionAsync(
        IUnitOfWork uow, TDbContext dbContext, string connectionString)
    {
        var txKey = $"SqlSugar_{(connectionString ?? string.Empty).ToSha256()}";
        var active = uow.FindTransactionApi(txKey) as SqlSugarTransactionApi;
        var creation = SqlSugarDbContextCreationContext.Current;

        if (active == null)
        {
            var client = await ClientFactory.CreateAsync(creation, dbContext);
            if (client.Ado.Connection.State != ConnectionState.Open) client.Open();
            if (uow.Options.IsolationLevel.HasValue)
                await client.Ado.BeginTranAsync(uow.Options.IsolationLevel.Value);
            else
                await client.Ado.BeginTranAsync();

            dbContext.Client = client;
            uow.AddTransactionApi(txKey,
                new SqlSugarTransactionApi(client.Ado.Transaction!, client, connectionString));
        }
        else
        {
            // 复用同一连接与同一事务：等价于 EF Core 的 ExistingConnection + UseTransaction
            creation.ExistingConnection = active.Transaction.Connection;
            creation.ExistingTransaction = active.Transaction;
            var client = await ClientFactory.CreateAsync(creation, dbContext);
            dbContext.Client = client;
            active.AttendedClients.Add(client);
        }
    }

    protected virtual Task<string> ResolveConnectionStringAsync(string name)
    {
        if (typeof(TDbContext).IsDefined(typeof(IgnoreMultiTenancyAttribute), false))
        {
            using (CurrentTenant.Change(null))
                return ConnectionStringResolver.ResolveAsync(name);
        }
        return ConnectionStringResolver.ResolveAsync(name);
    }
}
```

### 5.4 ClientFactory 要点

```csharp
public virtual Task<SqlSugarClient> CreateAsync(
    SqlSugarDbContextCreationContext creation, IAbpSqlSugarDbContext dbContext)
{
    var config = new ConnectionConfig
    {
        ConfigId = creation.ConfigId,
        DbType = dbContext.DbType,                       // 必须显式，不做隐式猜测
        ConnectionString = creation.ConnectionString,
        IsAutoCloseConnection = false,                   // UOW 内强制 false
        // MoreSettings / ConfigureExternalServices / AopEvents 由 dbContext.ConfigureConnection 补充
    };
    dbContext.ConfigureConnection(config);

    var client = creation.ExistingConnection == null
        ? new SqlSugarClient(config)
        : ClientFactorySupport.CreateWithExisting(config, creation.ExistingConnection, creation.ExistingTransaction);
    // CreateWithExisting：new SqlSugarClient(config) 后
    //   client.Ado.Connection = existingConnection;
    //   client.Ado.Transaction = existingTransaction;   // 仅参与方，不得再 BeginTran

    AopInstaller.Install(client, dbContext);            // 见 05-auditing / 06-domain-events
    dbContext.OnClientCreated(client);
    return Task.FromResult(client);
}
```

## 6. 事务与生命周期规则

### 6.1 client 生命周期

| 阶段 | 行为 |
|---|---|
| UOW 内首次请求 | 创建 client、`Open()`、按需 `BeginTranAsync`，登记 `SqlSugarDatabaseApi` / `SqlSugarTransactionApi` |
| UOW 内后续请求（同类型同连接串） | 直接返回 UOW 缓存的同一 client，共享同一 `IAdo` 与事务 |
| UOW 内另一上下文类型、同连接串 | 新建 client，但 `Ado.Connection`/`Ado.Transaction` 指向同一底层对象，加入 `AttendedClients` |
| UOW 内另一连接串（如跨租户库） | 独立 client + 独立事务 key，独立提交/回滚（无原子性承诺） |
| `CompleteAsync` | 只有 `StarterClient` 对应的事务被提交；参与方不提交 |
| `RollbackAsync` / 异常 / `Dispose` | 回滚事务；所有 client 关闭并释放；事件队列丢弃 |
| 非事务 UOW | 不 BeginTran；每条 SQL 自动提交；`CompleteAsync` 无事务可提交 |

### 6.2 禁止使用的 SqlSugar 自动事务

- `IAdo.UseTran(...)` / `UseTranAsync(...)` / `ITenant.UseTran`：自带 try/commit/rollback，返回 `DbResult<bool>` 且可吞异常到 `errorCallBack`，会架空 ABP UOW 的异常传播与回滚。
- `SugarUnitOfWork`（`SugarUnitOfWork.cs`）：`Commit()` 内调 `Tenant.CommitTran()`、`Dispose()` 内自动 `RollbackTran()` + `Close()`，与 ABP UOW 生命周期冲突。
- `ITenant.BeginTran()/CommitTran()`：对**所有**已注册连接统一开启/提交事务，粒度与 ABP 的「按连接串共享」不一致；多库场景如需 `ITenant`，仅把 `GetConnection(configId)` 当作连接工厂使用，事务仍按 §5.3 管理。

### 6.3 为什么不用全局 `SqlSugarScope` 作为 UOW 内 client

`SqlSugarScope`（`SqlSugarScope.cs` + `Abstract/SugarProvider/SqlSugarCoreProvider.cs`）通过 `CallContextAsync<SqlSugarClient>` 按异步流分派内部 client，并以「配置列表 HashCode + 是否异步方法 + IJob」计算 key。它解决的是「单例注入、多线程安全」，**并不知道 ABP UOW 的边界**：

- 同一异步流中 `requiresNew: true` 的子 UOW 需要全新事务，而 `SqlSugarScope` 会复用同一内部 client，导致子 UOW 与父 UOW 共用连接/事务。
- 同一异步流中切换到另一租户连接串时，Scope 的内部 client 不会按 ABP 的连接串 key 重新创建。

因此推荐：**`SqlSugarScope` 只用于 UOW 之外的只读/工具场景（如健康检查、CodeFirst 初始化）；UOW 内一律由 provider 显式 `new SqlSugarClient(config)`**。若团队坚持复用 Scope，必须证明其 key 计算能区分 UOW 边界，否则视为设计缺陷。

## 7. 关键配置

```csharp
[DependsOn(typeof(AbpDddDomainModule))]
public class AbpSqlSugarModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.TryAddTransient(
            typeof(ISqlSugarDbContextProvider<>),
            typeof(UnitOfWorkSqlSugarDbContextProvider<>));
        context.Services.TryAddTransient<IAbpSqlSugarClientFactory, AbpSqlSugarClientFactory>();
        // SqlSugarAsyncQueryableProvider 通过 ISingletonDependency 约定注册，见 02-repository
    }
}

// 应用侧：
context.Services.AddAbpSqlSugarDbContext<WmsDbContext>(options =>
{
    options.AddDefaultRepositories(includeAllEntities: false); // 仅聚合根，与 EF Core 一致
});
```

`AddAbpSqlSugarDbContext` 复用 `AbpCommonDbContextRegistrationOptions`（`src/Volo.Abp.Ddd.Domain/.../AbpCommonDbContextRegistrationOptions.cs`），可获得 `AddDefaultRepositories` / `AddRepository<TEntity,TRepository>` / `ReplaceDbContext` 等一致体验；`SqlSugarRepositoryRegistrar` 继承 `RepositoryRegistrarBase<TOptions>`，仅需实现 `GetEntityTypes(dbContextType)`（转发到上下文的 `GetEntityTypes()`）与两个 `GetRepositoryType(...)`。

## 8. 异常与边界处理

| 场景 | 处理 |
|---|---|
| UOW 外调用 | 抛 `AbpException`，信息同 EF Core；不要静默创建「游离 client」 |
| `IsolationLevel` 不被驱动支持 | 捕获 `InvalidOperationException` / `NotSupportedException`，记录与 EF Core 相同的警告（`Current database does not support transactions...`）并降级为非事务执行，**不要**把异常吞成成功 |
| `BeginTranAsync` 时连接未打开 | 先 `Open()`；共享连接场景校验 `ExistingConnection.State == Open`，否则抛出带连接串名的异常 |
| 参与方 client 调用 `CommitTran/RollbackTran` | 在适配层内部 API 上禁止暴露；`AttendedClients` 仅由 `SqlSugarTransactionApi` 统一结算 |
| `CompleteAsync` 重复调用 | 由 ABP `PreventMultipleComplete()` 处理，适配层无需重复判断 |
| 同步 `GetDbContext()` | 不提供；与新版 EF Core 适配一致，仅异步 API，避免 `AsyncHelper.RunSync` 死锁 |
| 事件发布阶段抛异常 | 由 UOW 捕获并回滚；已执行的 SQL 全部回滚（与 EF Core 一致，见 06 篇） |
| UOW 失败后的 client 释放 | 在 `Dispose`/失败路径同样 `Close + Dispose`，并清理 `AsyncLocal` 的 creation context（`using` 模式已保证） |
| 读写分离（`SlaveConnectionConfigs`） | 事务内强制主库：`client.Ado.IsDisableMasterSlaveSeparation = true`（写路径与事务内读必须主库，否则读到未提交数据不一致） |

## 9. 兼容性与验证要点

**必须实测的集成假设**（按目标数据库逐一执行）：

1. `client.Ado.Connection = 外部连接; client.Ado.Transaction = 外部事务;` 后，`Insertable/Updateable/Deleteable/Queryable` 生成的 `DbCommand` 是否携带该事务（可用 `Aop.OnLogExecuting` + 有意回滚验证：回滚后数据不存在即证明命令在事务内）。
2. `IsAutoCloseConnection=false` 时，连续多次 CRUD 与 `BeginTran/Commit` 之间连接不被提前关闭。
3. `CommitTranAsync` 在某些驱动上强转 `DbTransaction` 的行为是否满足需求；不满足则固定使用 `IDbTransaction.Commit()`。
4. `CommandTimeOut` 单位（秒）与 ABP `Timeout`（毫秒）换算正确。
5. 开启读写分离时，`IsDisableMasterSlaveSeparation=true` 是否强制所有 UOW 内 SQL 走主库。

**行为一致性测试（与 EF Core 适配层对拍）**：

- [ ] UOW 外访问异常（直接调用 provider；代理容器下仓储方法会自动开启 UOW，见 §3 注记）；UOW 内 client 单例；`requiresNew` 子 UOW 使用新 client 与新事务，子 UOW 回滚不影响父 UOW 数据。
- [ ] 两个上下文类型同连接串：第二上下文写入与第一上下文写入在同一事务，整体回滚。
- [ ] 非事务 UOW：写入即时可见，`CompleteAsync` 不报错。
- [ ] 事务 UOW 中抛 `AbpDbConcurrencyException` / 业务异常：全部回滚，连接与事务对象被释放（可用连接池计数/SQL Profiler 验证无泄漏）。
- [ ] 事件处理器内再次写库：与外层写入同事务（详见 06 篇）。
- [ ] `OnCompleted` 回调中 client 已释放后不再被使用（防止「UOW 结束后继续持有 client」的应用层误用，建议在 `IAbpSqlSugarDbContext.Client` getter 中加已释放检测并给出明确异常）。
