# 03 核心功能模块说明

> 所属系列：[使用指南](./README.md) ｜ 上一篇：[02 环境依赖与安装](./02-installation.md) ｜ 下一篇：[04 主要配置项](./04-configuration.md)

### 3.1 模块入口与依赖注入（`AbpSqlSugarModule`）

主库模块类 `Volo.Abp.SqlSugar.AbpSqlSugarModule` 声明了 `[DependsOn(typeof(AbpDddDomainModule))]`，在 `ConfigureServices` 中自动完成：

- 注册 `ISqlSugarDbContextProvider<>` → `UnitOfWorkSqlSugarDbContextProvider<>`（Transient）。
- 注册 `IAbpSqlSugarClientFactory` → `AbpSqlSugarClientFactory`（Transient）。
- 调用 `ConfigureSqlSugarEventBoxes()` 注册开放泛型的 Outbox/Inbox 实现，并将 `OutgoingEventRecord`、`IncomingEventRecord` 加入分布式实体事件忽略列表（防止事件记录表写入再次触发实体事件导致消息递归放大）。

业务模块只需在 `[DependsOn]` 中加入 `typeof(AbpSqlSugarModule)`，再调用 `services.AddAbpSqlSugarDbContext<TDbContext>(...)` 注册逻辑上下文即可。

### 3.2 工作单元（UOW）与事务

- **客户端获取**：业务代码不直接 `new SqlSugarClient` 做持久化，而是通过仓储或 `ISqlSugarDbContextProvider<TDbContext>.GetDbContextAsync()` 在 UOW 内获取。`DbContext.Client` 只有在 UOW 初始化完成后才能访问。
- **UOW 内缓存键**：`"{DbContext类型全名}_{连接串SHA256}"`，因此同一 UOW、同一连接串下多次获取同一个 `DbContext` 会复用同一个 `SqlSugarClient`。
- **共享事务键**：`"SqlSugar_{连接串SHA256}"`。同一 UOW 内**连接串相同**的不同上下文共享同一事务；**连接串不同**（例如不同租户独立库）不共享同一事务（无分布式 `TransactionScope`），不做跨库原子性承诺。
- **事务属主与参与方**：`SqlSugarTransactionApi` 区分发起事务的属主（`StarterClient`）和共享事务的参与方（`AttendedClients`）。只有 UOW 对事务 API 结算一次（提交/回滚）；参与方自身的 `CommitAsync`/`RollbackAsync` 是空操作，防止提前结束共享事务。
- **事务开启规则**：`[UnitOfWork(IsTransactional = true)]` 或事务型应用服务方法开启事务；HTTP GET 等默认非事务 UOW 不开启事务，写 SQL 执行即自动提交，适用于只读查询或单语句写入。开启事务失败时提供程序自动抛出回滚异常，不留下半提交数据。

### 3.3 逻辑数据库上下文（`AbpSqlSugarDbContext`）

上下文类继承 `AbpSqlSugarDbContext`（或实现 `IAbpSqlSugarDbContext`），它是「一组实体 + 一个连接串名 + 一套 SqlSugar 配置」的逻辑描述，本身不是数据库连接。

| 成员 | 默认值 / 行为 | 何时需要覆写 |
|---|---|---|
| `DbType`（抽象） | 无，必须实现 | 指定 SqlSugar 数据库类型（`DbType.Sqlite`、`SqlServer`、`MySql`、`PostgreSQL`、`Oracle` 等） |
| `ConnectionStringName` | 读取类上的 `[ConnectionStringName]` 特性（缺省按 ABP 约定） | 使用非 `Default` 命名连接串时 |
| `ConfigId` | 默认等于 `ConnectionStringName` | 多上下文共用连接串名但需隔离 SqlSugar 内部配置缓存时 |
| `GetEntityTypes()` | 扫描**当前上下文所在程序集**中带 `[SugarTable]` 且实现 `IEntity` 的非抽象类 | 实体在其他程序集（如共享项目），或需显式指定实体清单时（推荐显式返回列表） |
| `Client` | UOW provider 注入的当前 `SqlSugarClient` | 不覆写；UOW 外访问会抛 `AbpException` |
| `ConfigureConnection(ConnectionConfig)` | 设置 `MoreSettings.IsAutoUpdateQueryFilter = false`、`IsAutoDeleteQueryFilter = false` | 需要增加 `ConnectionConfig` 自定义连接参数（MoreSettings / 外部服务配置等）时，先 `base.ConfigureConnection(config)` |
| `OnClientCreated(SqlSugarClient)` | 空实现 | 安装自定义 AOP、CodeFirst 辅助初始化等（每个新 client 创建时调用）；内置 SQL 日志在该钩子之后以 `+=` 追加，不会覆盖这里用赋值方式配置的回调（见 `04-configuration.md` §4.5） |

### 3.4 仓储接口与 LINQ 白名单

默认注册后，实体可通过标准 ABP `IRepository<TEntity>` / `IRepository<TEntity, TKey>` 注入使用。

如需原生 SqlSugar 能力：

1. 将仓储转为 `ISqlSugarRepository<TEntity>`：
   - 直接注入 `ISqlSugarRepository<TEntity>`（或 `<TEntity, TKey>`），或调用扩展方法（`using Volo.Abp.Domain.Repositories;`）：
     - `repository.ToSqlSugarRepository()`：转为 `ISqlSugarRepository<TEntity>`。
     - `repository.GetSugarQueryableAsync()`：直接获取已应用 ABP 软删除/多租户过滤的原生 `ISugarQueryable<TEntity>`（不要求仓储引用转换）。
     - `repository.GetSqlSugarClientAsync()`：获取当前 UOW 的 `ISqlSugarClient`。
2. `ISqlSugarRepository<TEntity>` 自身方法：
   - `Task<ISqlSugarClient> GetClientAsync()`：当前 UOW 的 SqlSugar 客户端（归 UOW 管理，**不要手动 `Dispose`**）。
   - `Task<ISugarQueryable<TEntity>> GetSugarQueryableAsync()`：已拼好过滤条件的原生 SqlSugar 查询，可用 SqlSugar 全部能力（`Includes`、`Join`、复杂子查询等）。

**`GetQueryableAsync()`（标准 `IQueryable`）的白名单边界：**

| 类型 | 支持的方法 | 备注 |
|---|---|---|
| 链式过滤/投影 | `Where`、`Select` | `Where` lambda 内部支持常规字段比较与 `string.Contains`（生成 `LIKE`）等 SqlSugar 可翻译表达式 |
| 排序 | `OrderBy`、`OrderByDescending`、`ThenBy`、`ThenByDescending` | 排序通常在最终元素类型上应用；建议先排序再 `Select` 或按已验证写法组合 |
| 分页 | `Skip`、`Take` | **只接受常量整数参数**（不支持复杂表达式作为 `Skip`/`Take` 参数） |
| 终端判断与计数 | `Any`、`All`、`Count`、`LongCount` | `All` 内部通过谓词取反 + `Any` 下推为 SQL |
| 终端取单条 | `First`、`FirstOrDefault`、`Single`、`SingleOrDefault` | `First` 底层 `Take(1)`；`Single` 底层 `Take(2)` 检查是否多于一条 |
| 数值聚合 | `Min`、`Max`、`Sum`、`Average` | 支持对 `Select` 指定字段的聚合下推 |
| **不支持** | `Contains`（`IQueryable` 元素级 `Contains`）、`Last`、`LastOrDefault`、`GroupBy`、`Join`、`Distinct` 等未列明方法 | 抛出带方法名的 `NotSupportedException`；请改用 `GetSugarQueryableAsync()` 原生 SqlSugar 查询 |

### 3.5 软删除与数据过滤

- 实体实现 `ISoftDelete`（属性 `bool IsDeleted`）后，仓储查询（含 `FindAsync`/`GetAsync`/`GetQueryableAsync`/`GetSugarQueryableAsync`）自动拼接 `IsDeleted == false` 条件。
- `DeleteAsync` 对 `ISoftDelete` 实体执行**软删除**：UPDATE 设置 `IsDeleted = true`、`DeletionTime`、`DeleterId`（同时受并发戳保护）。
- `DeleteDirectAsync` 执行**物理删除**：直接 DELETE，不做软删除转换、不写审计字段、不发实体删除事件。
- 临时关闭过滤使用 ABP 标准 `IDataFilter` 的 `using` 作用域，离开 `using` 自动恢复：

  ```csharp
  using (_dataFilter.Disable<ISoftDelete>())
  {
      // 此处可查到已软删除记录
      var all = await _repository.GetListAsync();
  }
  ```

### 3.6 多租户

- 实体实现 `IMultiTenant`（属性 `Guid? TenantId`）后，查询自动按当前 `ICurrentTenant.Id` 过滤；`TenantId = null` 对应宿主（Host）数据。`IDisposable` 式 `using (currentTenant.Change(tenantId))` 可临时切换当前租户上下文，离开作用域自动还原。
- **独立数据库路由**：连接串由 ABP `IConnectionStringResolver.ResolveAsync(connectionStringName)` 解析（内部结合 `ICurrentTenant` 与 `ITenantStore`）。为某租户配置了专属连接串时，该租户自动使用该连接串；未配置时回退默认连接串（共享库）。
- 缓存与事务按连接串哈希隔离，不同租户库自然使用不同的 `SqlSugarClient` 与独立事务。
- 若上下文上的表属于全局共享表（不按租户分库），可在上下文类上标记 `[IgnoreMultiTenancy]`，连接串解析会强制在宿主身份下进行，避免被路由到租户独立库。
- **可选扩展模块 `AbpSqlSugarMultiTenancyModule`（`Volo.Abp.SqlSugar.MultiTenancy` 包）**：将默认 `ITenantStore` 替换为 `SqlSugarTenantStore`，先读 `appsettings.json` 的 `Tenants` 节，再叠加宿主库 `AbpSqlSugarTenants` 表（同 Id 或规范化名称冲突时数据库覆盖配置）；支持合并快照缓存、`appsettings` 热更新自动失效和 `SqlSugarTenantManager` 数据库侧 CRUD。完整配置与合并规则见 [04 主要配置项 §4.1.1](04-configuration.md)。

### 3.7 审计、主键与乐观并发

- 仓储在写入前调用 ABP 的 `IAuditPropertySetter`：
  - 插入：自动填充 `CreationTime`、`CreatorId`（若实现对应审计接口），生成初始 `ConcurrencyStamp`，并将空字符串 `Guid` 主键替换为新生成的 GUID。
  - 更新：刷新 `LastModificationTime`、`LastModifierId`，递增 `EntityVersion`（实现 `IHasEntityVersion` 时）。
  - 软删除：填充 `IsDeleted`、`DeletionTime`、`DeleterId`。
- **乐观并发**：实体实现 `IHasConcurrencyStamp`（`string ConcurrencyStamp`）即可启用。适配器使用快照机制记录读取时的原始并发戳，执行 UPDATE 时按「主键 + 原并发戳」匹配并写入新并发戳；受影响行数为 `0` 时抛出 `Volo.Abp.Domain.Entities.AbpDbConcurrencyException`，说明数据已被其他请求修改。

### 3.8 领域事件与事件盒（Outbox / Inbox）

- **本地/实体事件**：实体实现 `IGeneratesDomainEvents`（提供 `GetLocalEvents`/`GetDistributedEvents`/`ClearLocalEvents`/`ClearDistributedEvents`）后，聚合根登记的本地与分布式事件由仓储收集并移交给当前 UOW，在 **事务 Commit 之前**由 ABP 统一发布；UOW 回滚则不会发布。
- **实体变更事件**：仓储自动触发 `EntityCreatedEventData<T>`、`EntityUpdatedEventData<T>`、`EntityDeletedEventData<T>`（软删除更新已删除实体时按删除事件处理）。
- **Outbox / Inbox 持久化**：通过 `SqlSugarDbContextEventOutbox<TDbContext>` 与 `SqlSugarDbContextEventInbox<TDbContext>` 写入业务数据库表，实现「业务数据与待发事件同事务提交」，避免「业务提交成功但消息未发出」。
  - 默认表名：`AbpEventOutbox`、`AbpEventInbox`（表前缀取自 `AbpCommonDbProperties.DbTablePrefix`，默认 `Abp`）。
  - Inbox 通过 `MessageId` 索引配合上层去重，状态字段 `Status` 在 `Pending`（待处理）、`Processed`（已处理）、`Discarded`（已丢弃）间流转，并记录 `RetryCount`、`NextRetryTime`、`HandledTime`。

---

> [返回使用指南目录](./README.md) ｜ [← 上一篇：02 环境依赖与安装](./02-installation.md) ｜ [下一篇：04 主要配置项 →](./04-configuration.md)
