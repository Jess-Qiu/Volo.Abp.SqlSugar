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

---

> [返回使用指南目录](./README.md) ｜ [← 上一篇：03 核心功能模块](./03-core-modules.md) ｜ [下一篇：05 常见使用流程与示例 →](./05-tutorials.md)
