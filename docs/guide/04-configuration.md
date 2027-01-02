# 04 主要配置项及其含义

> 所属系列：[使用指南](./README.md) ｜ 上一篇：[03 核心功能模块](./03-core-modules.md) ｜ 下一篇：[05 常见使用流程与示例](./05-tutorials.md)

### 4.1 连接串配置

**方式一：配置文件（`appsettings.json`）**

```json
{
  "ConnectionStrings": {
    "Default": "Data Source=app.db",
    "Warehouse": "Data Source=warehouse.db"
  }
}
```

代码中默认使用 `ConnectionStrings:Default`；若上下文标记 `[ConnectionStringName("Warehouse")]`，则读取 `ConnectionStrings:Warehouse`。

**方式二：代码配置**

```csharp
context.Services.Configure<AbpDbConnectionOptions>(options =>
{
    options.ConnectionStrings.Default = "Data Source=app.db";
});
```

**多租户独立数据库配置（ABP 默认租户存储）**：通过 ABP `ITenantStore` 配置租户专属连接串（`AbpDefaultTenantStoreOptions` 的配置节通常为 `Tenants`，每项可带 `Id`、`Name`、`ConnectionStrings` 字典）。当 `ICurrentTenant` 为某租户且该租户在 `ConnectionStrings` 中配置了对应连接串名（如 `Default`）时，`IConnectionStringResolver` 会优先返回租户连接串；否则回退到默认连接串。无需在本项目中额外声明 `TenantConnectionStrings` 之类的专用键。

### 4.1.1 用数据库租户表提供多租户配置（`Volo.Abp.SqlSugar.MultiTenancy`）

若希望租户列表和每租户连接串保存在数据库表中、支持运行时增删改查而非写死在 `Tenants` JSON 里，可引用扩展包 `Volo.Abp.SqlSugar.MultiTenancy` 并在宿主模块声明依赖 `AbpSqlSugarMultiTenancyModule`：

```csharp
[DependsOn(typeof(AbpSqlSugarMultiTenancyModule))] // 传递依赖 AbpSqlSugarModule 与 AbpMultiTenancyModule
public class MyAppModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.Configure<AbpSqlSugarTenantStoreOptions>(options =>
        {
            options.DbType = DbType.Sqlite;          // 非 Sqlite 数据库必须显式指定
            options.AutoCreateTable = true;          // 可选：启动时 CodeFirst 建表（默认 false）
            options.SeedTenants.Add(new TenantConfiguration(tenantAId, "tenant-a")
            {
                ConnectionStrings = { ["Default"] = "Data Source=tenant-a.db" }
            });
        });
    }
}
```

要点：

- 模块会将 ABP 默认的 `DefaultTenantStore` 替换为 `SqlSugarTenantStore`（`ITenantStore`），数据库表名为 `AbpSqlSugarTenants`；原有 `MultiTenantConnectionStringResolver`、行级 `TenantId` 过滤、缓存键规则完全不变。
- **先读 appsettings 再读数据库（数据库覆盖）**：`SqlSugarTenantStore` 先取 ABP 已绑定的 `AbpDefaultTenantStoreOptions.Tenants`（即 `appsettings.json` 顶层 `Tenants` 节或环境变量 `Tenants__...`）作为基础，再叠加数据库表记录；同 `Id` 或同规范化名称冲突时以数据库记录为准，单边存在时保留该来源记录。appsettings 项未写 `NormalizedName` 时自动按 `Name` 规范化补齐。
- 选项既可用代码 `Configure<AbpSqlSugarTenantStoreOptions>` 配置，也可在 `appsettings.json` 的 `SqlSugarMultiTenancy` 节中配置（字段与选项属性同名，不含 `SeedTenants` 时也可仅靠代码种子初始化）。
- 主要选项：`DbType`、`ConnectionStringName`（默认 `Default`，从 `AbpDbConnectionOptions.ConnectionStrings` 取宿主库连接串）、`ConnectionString`（可选显式连接串，优先于名称查找）、`IsCacheEnabled`（默认 true）、`CacheDuration`（默认 5 分钟）、`AutoCreateTable`（默认 false）、`SeedTenants`（按 Id 幂等写入的种子列表）。
- **防递归设计**：Store 与 CRUD 使用独立的短生命周期 `SqlSugarClient` 直读宿主注册表，不走仓储/UOW/`IConnectionStringResolver`，因此在无 UOW 的租户解析阶段或当前处于租户上下文时也不会死循环。
- 缓存与失效：按合并快照缓存（含代数编号）。`SqlSugarTenantManager` 写入或 `IOptionsMonitor<AbpDefaultTenantStoreOptions>` 捕获到 appsettings 变更时会立即递增代数使快照失效；手动改库未触发通知时最迟在 `CacheDuration` 后刷新。多实例部署时进程内缓存不跨节点同步。
- 运行时管理使用注入 `SqlSugarTenantManager`（`CreateAsync` / `UpdateAsync` / `DeleteAsync` / `GetAsync` / `GetListAsync`），它**只读写数据库表**：写入与 appsettings 同 Id/同名记录会覆盖静态配置，删除数据库覆盖记录后会自动回落到 appsettings 原配置；要查看合并后的完整列表请注入 `ITenantStore.GetListAsync()`。`SqlSugarTenantStoreInitializer` 提供手动 `EnsureTableAsync` 与 `SeedAsync`。
- 租户记录只存连接串注册信息，**不自动为租户创建业务数据库或业务表**；删除租户记录也不会删除物理数据库。完整可运行演示见 `example/Volo.Abp.SqlSugar.Example.TenantStore/README.md`（端口 5103）。

### 4.2 `AddAbpSqlSugarDbContext` 注册选项

`context.Services.AddAbpSqlSugarDbContext<TDbContext>(options => { ... })` 接收 `Action<IAbpCommonDbContextRegistrationOptionsBuilder>`（内部实际类型为 `AbpSqlSugarDbContextRegistrationOptions`）。

| 选项方法 / 参数 | 含义 | 默认值 / 注意事项 |
|---|---|---|
| `options.AddDefaultRepositories()` | 为 `GetEntityTypes()` 发现的实体注册默认 `IRepository<TEntity>`（针对 `IEntity<Guid>` 等默认主键约定） | `includeAllEntities` 默认按 ABP 约定处理；为覆盖所有声明实体（含非默认聚合根接口）推荐传 `includeAllEntities: true` |
| `options.AddDefaultRepositories(includeAllEntities: true)` | 同时为所有实体注册 `IRepository<TEntity, TKey>` 泛型仓储 | 常用配置，示例 `WarehouseFullModule` 即采用此写法 |
| `options.ReplaceDbContext(typeof(OtherDbContext), MultiTenancySides.Both)` 或上下文上的 `[ReplaceDbContext]` 特性 | 用一个 SqlSugar 上下文替换其他上下文接口/类型的解析，支持按宿主/租户侧路由 | 支持 ABP 约定的多实现合并解析；替换链若形成循环会抛 `AbpException`（`Circular DbContext replacement found`） |
| `options.Entity<TEntity>(o => ...)` | 配置指定实体的 SqlSugar 专属选项（底层注册到 `AbpSqlSugarOptions`） | 见下表 `AbpSqlSugarEntityOptions<TEntity>` |

**实体级选项 `AbpSqlSugarEntityOptions<TEntity>`：**

| 属性 | 类型与默认值 | 含义与约束 |
|---|---|---|
| `BatchSize` | `int`，默认 `500` | 批量插入/更新与批量 `IN` 查询的分批大小，控制单条 SQL 参数数量避免数据库参数上限；必须 `> 0`，否则写入时抛 `AbpException`（`BatchSize must be greater than zero.`） |
| `DefaultWithDetailsFunc` | `Func<ISugarQueryable<TEntity>, ISugarQueryable<TEntity>>?`，默认 `null` | `GetAsync(id, includeDetails: true)` 等需要加载关联详情时应用的默认原生查询（如 `q => q.Includes(x => x.Items)`）；因为直接操作 `ISugarQueryable`，**不受 `IQueryable` 白名单限制** |

### 4.3 SqlSugar 连接创建时的内置行为

通过 `AbpSqlSugarClientFactory` 创建客户端时，除 `DbType`、`ConnectionString`、`ConfigId` 外，固定执行以下策略（一般无需修改）：

- `IsAutoCloseConnection = false`：连接不随单条 SQL 自动关闭，生命周期由 UOW 统一管理并在 UOW 结束时释放。
- `IsDisableMasterSlaveSeparation = true`：UOW 内读写强制走主库，避免读写分离下读不到当前事务未提交数据。
- `MoreSettings.IsAutoUpdateQueryFilter = false`、`IsAutoDeleteQueryFilter = false`：禁止 SqlSugar 在 UPDATE/DELETE 语句上隐式叠加全局 QueryFilter（过滤统一由 `SqlSugarRepositoryFilterer` 显式拼接）。
- 在 `OnClientCreated` 之后通过 `IAbpSqlSugarSqlLoggingInstaller` 以 `+=` 追加 AOP SQL 日志回调（默认关闭，见 §4.5；不会覆盖宿主自定义回调）。

### 4.4 事件盒（Outbox / Inbox）配置

在 `ConfigureServices` 中配置 `AbpDistributedEventBusOptions`（`using Volo.Abp.SqlSugar.DistributedEvents;`、`using Volo.Abp.EventBus.Distributed;`）：

```csharp
context.Services.Configure<AbpDistributedEventBusOptions>(options =>
{
    options.Outboxes.Configure(config =>
    {
        config.UseSqlSugar<WarehouseDbContext>();
        // ABP 默认值为 true（后台自动发送）。需要手动调用 Outbox API 或关闭后台消费时设为 false：
        config.IsSendingEnabled = false;
    });
    options.Inboxes.Configure(config =>
    {
        config.UseSqlSugar<WarehouseDbContext>();
        // ABP 默认值为 true（后台自动处理）。
        config.IsProcessingEnabled = false;
    });
});
```

| 配置项 | 含义与要求 |
|---|---|
| `UseSqlSugar<TDbContext>()` | 将 Outbox/Inbox 存储实现设为 SqlSugar 对应实现；`TDbContext` 必须继承 `AbpSqlSugarDbContext` 并实现 `IHasSqlSugarEventOutbox`（或 `IHasSqlSugarEventInbox`） |
| `DatabaseName`（由 `UseSqlSugar` 自动设置） | 自动设为 `TDbContext` 的 `[ConnectionStringName]` 连接串名，确保事件盒与业务数据落同一个数据库，支持同一 UOW 事务 |
| `IsSendingEnabled`（Outbox） | 后台发送器开关；生产环境通常保持默认 `true`，演示环境若要手动查看/删除可设为 `false` |
| `IsProcessingEnabled`（Inbox） | 后台消费器开关；含义同上 |

### 4.5 SqlSugar AOP SQL 日志

主库内置了基于 SqlSugar AOP 的 SQL 日志组件（`Volo.Abp.SqlSugar.Logging` 命名空间），默认关闭，**只支持代码 `Configure` 配置，不读取 `appsettings.json`**。

只需配置四项选项：

| 选项 | 类型 | 默认值 | 说明 |
|---|---|---|---|
| `IsEnabled` | `bool` | `false` | 是否启用 SQL 日志；回调执行时实时判断，运行期修改立即生效 |
| `ExecutingLogLevel` | `LogLevel` | `Debug` | SQL 执行前（`OnLogExecuting`）日志级别 |
| `ExecutedLogLevel` | `LogLevel` | `Information` | SQL 执行完成（`OnLogExecuted`）日志级别，含执行耗时 |
| `ErrorLogLevel` | `LogLevel` | `Error` | SQL 执行出错（`OnError`）日志级别，含异常对象、失败 SQL 与耗时 |

**直接可用的代码配置**（写在模块 `ConfigureServices` 中）：

```csharp
using Microsoft.Extensions.Logging;
using Volo.Abp.SqlSugar.Logging;

context.Services.Configure<AbpSqlSugarSqlLoggingOptions>(options =>
{
    options.IsEnabled = true;
    options.ExecutingLogLevel = LogLevel.Debug;
    options.ExecutedLogLevel = LogLevel.Information;
    options.ErrorLogLevel = LogLevel.Error;
});
```

#### 拦截范围与日志内容

- `OnLogExecuting`：SQL 文本、参数列表、`DbType`、`ConfigId`，并启动计时。
- `OnLogExecuted`：SQL 文本、参数列表、`ElapsedMs`（毫秒）、与执行前关联的 `ExecutionId`。SqlSugar 此回调签名不带耗时，组件通过异步上下文栈配对计算。
- `OnError`：失败 SQL（`ex.Sql` 或执行前记录的 SQL）、参数、`ElapsedMs`、异常消息与堆栈（作为异常对象传给 `ILogger`）。失败只记错误日志，不伪造“执行完成”日志，也不吞异常。
- 日志类别固定为 `Volo.Abp.SqlSugar.SqlLogging`（常量 `AbpSqlSugarSqlLoggingInstaller.LoggerCategoryName`），使用 `ILogger` 结构化字段输出，**不输出连接串**。不拦截实体审计/差异回调（`DataExecuting`、`OnDiffLogEvent`）和读取器辅助回调。

#### 内置参数脱敏与截断（固定规则，不额外占选项）

- 参数名包含 `password`、`pwd`、`secret`、`token`、`connectionstring`、`accesskey`、`privatekey`、`credential`（不区分大小写）时，值输出为 `***`。
- 参数值超过 128 字符截断追加 `...`；SQL 超过 2000 字符同样截断；`byte[]` 只记字节数；`null` 参数安全输出。
- 如果 SQL 是用字符串拼接的，敏感字面值会直接出现在 SQL 文本里而无法按参数名识别；请始终使用参数化查询。

#### 输出目标：控制台与文件

**控制台**：ASP.NET Core `WebApplication.CreateBuilder` 默认已注册 Console Provider。注意 AOP 选项里的 `ExecutingLogLevel = Debug` 只决定传给 `ILogger` 的级别，最终是否打印由宿主日志过滤规则决定。默认宿主最小级别通常是 `Information`，想看到执行前 Debug 日志，在 `Program.cs` 加一行代码过滤放行即可（不需要改 `appsettings.json`）：

```csharp
builder.Logging.AddFilter("Volo.Abp.SqlSugar.SqlLogging", LogLevel.Debug);
```

不想看执行前明细时去掉这行即可，控制台只显示“执行后（含耗时）”和“出错”。

**文件**：主库不捆绑任何文件日志包，文件输出通过标准 `ILogger` Provider 接入。以 Serilog 为例，消费方先安装 `Serilog.Extensions.Hosting` 和 `Serilog.Sinks.File` 包，然后在 `Program.cs` 配置（同样纯代码，无需 `appsettings.json`）：

```csharp
using Serilog;
using Serilog.Events;
using Serilog.Extensions.Hosting;

builder.Host.UseSerilog((_, _, cfg) => cfg
    .MinimumLevel.Information()
    .MinimumLevel.Override("Volo.Abp.SqlSugar.SqlLogging", LogEventLevel.Debug)
    .WriteTo.Console()
    .WriteTo.File(
        "Logs/sql-.log",
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 14
    ));
```

上述配置会同时写控制台与按天滚动的文件（保留最近 14 个文件），SQL 日志因类别覆盖配置而以 Debug 级别进入文件。

#### 覆盖范围与使用边界

- **已自动覆盖**：主库 `AbpSqlSugarClientFactory` 创建的 UOW 业务客户端，以及 `Volo.Abp.SqlSugar.MultiTenancy` 的 `SqlSugarTenantClientFactory` 创建的租户注册表读写客户端。回调在 `OnClientCreated` 之后以 `+=` 追加，同一 `ConnectionConfig` 不会重复安装。
- **不自动覆盖**：代码里手工 `new SqlSugarClient(...)` 的独立客户端（例如示例启动时用 `CodeFirst.InitTables` 建表的那个客户端）。如需让这些客户端也输出日志，注入 `IAbpSqlSugarSqlLoggingInstaller` 并对自建 `ConnectionConfig` 调 `Install(config)`：

```csharp
var config = new ConnectionConfig { DbType = DbType.Sqlite, ConnectionString = cs, AopEvents = new AopEvents() };
installer.Install(config);
using var client = new SqlSugarClient(config);
```

完整运行示例见 `example/Volo.Abp.SqlSugar.Example.TenantStore`（已在模块中按上面四行开启，`Program.cs` 放行 Debug，直接 `dotnet run` 调接口即可在控制台看到 SQL 日志）。

---

> [返回使用指南目录](./README.md) ｜ [← 上一篇：03 核心功能模块](./03-core-modules.md) ｜ [下一篇：05 常见使用流程与示例 →](./05-tutorials.md)
