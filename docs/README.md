# ABP DDD 领域抽象的 SqlSugar 适配层落地文档

> 目标：在不修改 ABP 框架与 SqlSugar 源码的前提下，新增一个 `Volo.Abp.SqlSugar` 适配项目，把 ABP DDD 的领域抽象（UOW / 仓储 / 软删除 / 多租户 / 审计 / 领域事件）对接到 SqlSugar ORM 上，使上层应用服务、领域服务可以像使用 `Volo.Abp.EntityFrameworkCore` 一样使用 `IRepository<TEntity, TKey>`、`[UnitOfWork]`、`IDataFilter`、`ICurrentTenant`、`IAuditPropertySetter` 与领域事件体系。
>
> 本文档是**实施蓝图**：所有 ABP 侧接口签名来自 `D:/Development/repo/abp/framework` 源码，所有 SqlSugar 侧 API 来自 `D:/Development/repo/Orm/SqlSugar` 源码（`Src/Asp.NetCore2/SqlSugar`，包版本 `5.1.4.222`，`netstandard2.1`）。文档中的 C# 代码为**关键骨架**，标注了需要补全与需要实测验证的位置，不是可直接编译交付的完整实现。

## 0. 文档导航（按目录分类）

### 使用指南（`docs/guide/` 子目录）

| 文件 | 适用对象 | 内容 |
|---|---|---|
| [guide/README.md](guide/README.md) | 首次使用本项目的开发者与日常开发者 | 按主题拆分的 8 篇使用指南总目录（项目简介、安装步骤、核心功能模块、配置项、常见流程与示例、命令行与接口调用、常见问题排查、版本与变更记录），含各篇范围说明与分角色阅读路线 |

### 架构与落地总览（本文件，`docs/README.md`）

本文件下半部分（第 1~7 节）为**设计蓝图与架构总览**，包含总体结论、与 EF Core 实现的能力对照、新增类型总览、全局架构调用链、实施顺序与验证清单。

### 核心能力适配详解（`docs/features/` 子目录）

| 文件 | 主题 | 核心问题 |
|---|---|---|
| [features/01-unit-of-work.md](features/01-unit-of-work.md) | 工作单元与事务 | SqlSugarClient 如何纳入 ABP UOW；无 SaveChanges 时 `CompleteAsync` 的语义；跨上下文事务共享 |
| [features/02-repository.md](features/02-repository.md) | 仓储 | `IRepository<,>` 全契约映射；`ISugarQueryable` 不是 `IQueryable` 的适配方案；异步查询提供器 |
| [features/03-soft-delete.md](features/03-soft-delete.md) | 软删除 | `ISoftDelete` 过滤、删除改更新、硬删除通道、与 SqlSugar `IsLogic()` 的取舍 |
| [features/04-multi-tenancy.md](features/04-multi-tenancy.md) | 多租户 | `IMultiTenant` 过滤、租户独立库连接串路由、与 SqlSugar `ITenant`/`[Tenant]` 的边界 |
| [features/05-auditing.md](features/05-auditing.md) | 审计 | 审计属性赋值、GUID 主键、并发戳、实体变更历史（DiffLog） |
| [features/06-domain-events.md](features/06-domain-events.md) | 领域事件 | 实体变更事件、聚合根领域事件的收集与延迟发布、Outbox/Inbox、与 UOW 提交的时序 |

## 1. 总体结论（先读这一段）

1. **UOW 可以直接对齐**：ABP UOW 只要求数据访问层提供 `IDatabaseApi` / `ITransactionApi` 两个桥接对象（见 `src/Volo.Abp.Uow/Volo/Abp/Uow/`）。SqlSugar 的 `SqlSugarClient.Ado.BeginTranAsync()` 返回的 `IDbTransaction` 完全可以包装成 `ITransactionApi`。这部分与 `Volo.Abp.MongoDB` 的 `MongoDbDatabaseApi` / `MongoDbTransactionApi` 同构，风险最低。
2. **`CompleteAsync` 的 `SaveChangesAsync` 循环对 SqlSugar 是 no-op，必须接受这一语义差异**：SqlSugar 没有 ChangeTracker，`Insertable/Updateable/Deleteable` 调用即执行 SQL。因此 `SqlSugarDatabaseApi` **不实现** `ISupportsSavingChanges`，UOW 的一致性由「事务未提交」而非「变更未保存」保证。
3. **最大的工作量在读路径**：SqlSugar 的 `ISugarQueryable<T>` **不实现** `System.Linq.IQueryable<T>`（源码中不存在 `IQueryProvider` 实现）。ABP 的 `RepositoryBase<TEntity>`、`RepositoryAsyncExtensions`、应用层的 `GetQueryableAsync()` 全部建立在 `IQueryable<T>` + `IAsyncQueryableProvider` 之上，因此必须提供一个**受限 LINQ 适配器**（`SqlSugarQueryable<T>` + `SqlSugarQueryProvider` + `SqlSugarAsyncQueryableProvider`），并明确其白名单能力边界。
4. **横切概念（软删除/多租户/审计/事件）没有 EF Core 那样的统一拦截点**，适配策略统一为：**仓储写入方法内显式织入（主路径，强保证）+ SqlSugar AOP 作为补充（覆盖绕过仓储的原生调用，弱保证）**。不要指望 `Aop.DataExecuting` 能替代 EF Core 的 `ChangeTracker` 事件。
5. **软删除、多租户过滤推荐在查询构建处显式拼接 `Where`**（参照 `Volo.Abp.MongoDB` 的 `MongoDbRepositoryFilterer`），而不是依赖 SqlSugar 全局 `QueryFilter`：后者挂载在 `SqlSugarProvider` 实例上、以实体类型/接口为键，无法感知 ABP `IDataFilter.Disable<T>()` 的作用域语义，且 `Updateable/Deleteable` 是否套用过滤器还受 `ConnMoreSettings.IsAutoUpdateQueryFilter` / `IsAutoDeleteQueryFilter` 影响，容易误伤软删除更新语句。
6. **SqlSugar 自带的 `SugarUnitOfWork`、`SimpleClient<T>`、`ITenant`、`[Tenant(configId)]`、`IsLogic()` 逻辑删除均不直接复用为 ABP 的实现**，只在文档中作为对照与可选能力说明，避免两套 UOW/多租户语义叠加。

## 2. 与 EF Core 适配层的能力对照

| 能力 | EF Core 实现位置 | SqlSugar 适配方案 | 对齐程度 |
|---|---|---|---|
| UOW 内上下文复用 | `UnitOfWorkDbContextProvider`（key=类型+连接串 SHA256） | `UnitOfWorkSqlSugarDbContextProvider`，同一 key 规则 | 完全对齐 |
| UOW 事务开启/共享/提交/回滚 | `EfCoreTransactionApi`（共享 `IDbContextTransaction`） | `SqlSugarTransactionApi`（共享 `IDbTransaction` + 共享 `IDbConnection`） | 完全对齐（需实测共享事务赋值） |
| `SaveChanges` 统一提交 | `AbpDbContext.SaveChangesAsync` | 无此概念，写操作即时 SQL | 语义差异（文档明示） |
| 默认仓储注册 | `EfCoreRepositoryRegistrar` 反射 `DbSet<>` | `SqlSugarRepositoryRegistrar`，实体集合来自上下文声明/程序集扫描 | 对齐（实体发现方式不同） |
| `IQueryable` 查询与异步扩展 | EF Core 原生 + `EfCoreAsyncQueryableProvider` | 自建受限 `IQueryable` 适配器 + `SqlSugarAsyncQueryableProvider` | 部分对齐（白名单） |
| 软删除转换 | `ApplyAbpConceptsForDeletedEntity`（Reload + IsDeleted=true） | 仓储内「删除改更新」 | 对齐（实现位置不同） |
| 软删除/多租户查询过滤 | 模型级 `HasQueryFilter`（+UDF 翻译） | 查询构建时 `Where` 拼接（可选叠加 `QueryFilter`） | 对齐（非模型级，Join/原生 SQL 需自行处理） |
| 审计属性 | ChangeTracker 事件 + `IAuditPropertySetter` | 仓储写入前调用 `IAuditPropertySetter`，AOP `DataExecuting` 兜底 | 对齐（绕过仓储时弱保证） |
| 乐观并发 | `IHasConcurrencyStamp` + EF 并发令牌 + `AbpDbConcurrencyException` | `UPDATE ... WHERE Id AND ConcurrencyStamp = old`，影响行数 0 抛 `AbpDbConcurrencyException` | 对齐（需原始值快照策略） |
| 实体变更事件 | ChangeTracker 事件 → `IEntityChangeEventHelper` | 仓储方法内调用 `IEntityChangeEventHelper` | 对齐（导航属性变更事件不支持） |
| 聚合根领域事件 | `CreateEventReport` → UOW 事件队列 | 仓储内收集 `IGeneratesDomainEvents` → UOW 事件队列 | 对齐 |
| 事件发布时机 | `SaveChanges` 后、`Commit` 前，循环发布并再次 SaveChanges | SQL 已执行、`Commit` 前发布；循环中的再次 SaveChanges 为 no-op | 基本对齐（时序差异已文档化） |
| Outbox / Inbox | `DbContextEventOutbox` / `DbContextEventInbox`（EF 实体表） | `SqlSugarDbContextEventOutbox` / `...Inbox`（同表结构，SqlSugar 读写） | 对齐 |
| 实体变更历史 | `EntityHistoryHelper`（ChangeTracker 快照） | 可选 `Aop.OnDiffLogEvent` → `EntityChangeInfo` | 部分对齐（无导航/属性级原值语义差异） |
| 显式加载导航 `ISupportsExplicitLoading` | `Entry(...).Collection/Reference.LoadAsync` | 不支持（或 `Includes` 二次查询模拟） | 不支持 |
| 数据库迁移 | `MigrateAsync` + 分布式锁基类 | SqlSugar `CodeFirst` + 自建迁移基类（可选） | 不对齐（另行设计，不在本六篇范围） |

## 3. 新增项目与类型总览

建议项目：`src/Volo.Abp.SqlSugar/Volo.Abp.SqlSugar.csproj`

- `TargetFramework` 与 ABP 主库一致（当前工作区为 `net10.0`）。
- `ProjectReference`：`Volo.Abp.Ddd.Domain`、`Volo.Abp.Json`（Outbox/Inbox 序列化需要）。
- `PackageReference`：`SqlSugarCore`（与 `D:/Development/repo/Orm/SqlSugar` 同版本线；若直接引用源码则引用 `Src/AspNetCore2/SqlSugar/SqlSugar.csproj`，注意其 `netstandard2.1` 与各数据库驱动包）。
- 模块：`[DependsOn(typeof(AbpDddDomainModule))] public class AbpSqlSugarModule : AbpModule`。

| 命名空间 | 类型 | 职责 |
|---|---|---|
| `Volo.Abp.SqlSugar` | `AbpSqlSugarModule` | 注册 provider、异步查询提供器、Outbox/Inbox |
| `Volo.Abp.SqlSugar.MultiTenancy` | `AbpSqlSugarMultiTenancyModule`（可选扩展包） | 用 `SqlSugarTenantStore` 替换默认 `ITenantStore`，合并 `Tenants` 配置与数据库租户表并提供 CRUD、缓存与初始化器 |
| `Volo.Abp.SqlSugar` | `IAbpSqlSugarDbContext` / `AbpSqlSugarDbContext` | 逻辑数据库上下文：连接串名、ConfigId、DbType、实体集合、过滤器与 AOP 配置 |
| `Volo.Abp.SqlSugar` | `ISqlSugarDbContextProvider<TDbContext>` | 对仓储暴露 `GetDbContextAsync()` |
| `Volo.Abp.SqlSugar.DependencyInjection` | `AbpSqlSugarDbContextRegistrationOptions`、`SqlSugarRepositoryRegistrar`、`AbpSqlSugarServiceCollectionExtensions.AddAbpSqlSugarDbContext` | 复用 `AbpCommonDbContextRegistrationOptions` 的注册体系 |
| `Volo.Abp.SqlSugar.DependencyInjection` | `SqlSugarDbContextCreationContext`（AsyncLocal） | 在创建 client 时传递连接串、ConfigId、已有连接/事务 |
| `Volo.Abp.SqlSugar.Clients` | `IAbpSqlSugarClientFactory` / `AbpSqlSugarClientFactory` | 由 `ConnectionConfig` 创建并初始化 `SqlSugarClient`，安装 AOP |
| `Volo.Abp.SqlSugar.Linq` | `SqlSugarQueryable<T>` / `SqlSugarQueryProvider` | 受限 `IQueryable<T>` 适配器 |
| `Volo.Abp.SqlSugar.Linq` | `SqlSugarAsyncQueryableProvider` | 实现 `Volo.Abp.Linq.IAsyncQueryableProvider` |
| `Volo.Abp.Uow.SqlSugar` | `UnitOfWorkSqlSugarDbContextProvider<TDbContext>` | UOW 集成、连接串解析、事务开启与共享 |
| `Volo.Abp.Uow.SqlSugar` | `SqlSugarDatabaseApi` | `IDatabaseApi`（不实现 `ISupportsSavingChanges`） |
| `Volo.Abp.Uow.SqlSugar` | `SqlSugarTransactionApi` | `ITransactionApi, ISupportsRollback` |
| `Volo.Abp.Domain.Repositories.SqlSugar` | `SqlSugarRepository<TDbContext,TEntity>` / `<...,TKey>` | `IRepository` 实现与横切织入 |
| `Volo.Abp.Domain.Repositories.SqlSugar` | `SqlSugarRepositoryFilterer` | 软删除/多租户 `Where` 拼接（参照 `MongoDbRepositoryFilterer`） |
| `Volo.Abp.Domain.Repositories.SqlSugar` | `SqlSugarDomainEventCollector` | 聚合根领域事件收集到 UOW 队列 |
| `Volo.Abp.SqlSugar.EntityHistory` | `SqlSugarEntityHistoryHelper`（可选） | DiffLog → `EntityChangeInfo` |
| `Volo.Abp.SqlSugar.DistributedEvents` | `SqlSugarDbContextEventOutbox<T>` / `...Inbox<T>`、`IHasEventOutbox` / `IHasEventInbox` | 事件盒持久化 |

## 4. 全局架构与调用链

```text
应用服务 / 领域服务
   │  [UnitOfWork]（Volo.Abp.Uow 拦截器，不变）
   ▼
IUnitOfWorkManager.Current
   │  GetDbContextAsync()
   ▼
UnitOfWorkSqlSugarDbContextProvider<TDbContext>
   ├─ IConnectionStringResolver（含多租户解析，Volo.Abp.MultiTenancy）
   ├─ key = "{DbContextType}_{SHA256(connStr)}"        → SqlSugarDatabaseApi（缓存于 UOW）
   ├─ key = "SqlSugar_{SHA256(connStr)}"               → SqlSugarTransactionApi（共享于 UOW）
   └─ IAbpSqlSugarClientFactory → SqlSugarClient（IsAutoCloseConnection=false）
   ▼
SqlSugarRepository<TDbContext,TEntity,TKey>
   ├─ 读：GetSugarQueryableAsync → SqlSugarRepositoryFilterer（软删除/多租户 Where）
   │       → SqlSugarQueryable<T>（IQueryable 适配）→ SqlSugarAsyncQueryableProvider（异步执行）
   ├─ 写：IAuditPropertySetter / GuidGenerator / 并发戳
   │       → Insertable / Updateable / Deleteable（立即 SQL，处于 UOW 事务内）
   │       → IEntityChangeEventHelper + SqlSugarDomainEventCollector（事件入 UOW 队列）
   ▼
UnitOfWork.CompleteAsync()
   1. SaveChangesAsync()           → 对 SqlSugar 为 no-op
   2. 发布本地/分布式事件（可写 Outbox 表，仍同事务）→ 再次 SaveChangesAsync（no-op）
   3. CommitTransactionsAsync()    → SqlSugarTransactionApi.CommitAsync()（IDbTransaction.Commit）
```

## 5. 实施顺序建议

1. **01 UOW**：先跑通「UOW 内创建 client、事务提交/回滚、UOW 外抛异常」，这是全部后续工作的地基。
2. **02 仓储（写路径）**：Insert/Update/Delete + 审计 + 事件，不依赖 LINQ 适配器即可验证。
3. **03/04 过滤与多租户**：只影响读路径与删除路径，可在写路径稳定后叠加。
4. **02 仓储（读路径 LINQ 适配器）**：白名单逐步扩大，每扩一个 LINQ 方法补一组集成测试。
5. **05 实体历史 / 06 Outbox**：作为增强项最后接入。

## 6. 实现现状（2026-12-29 更新）

代码已按本文档落地为真实项目：`src/Volo.Abp.SqlSugar/`（已挂载到 `Volo.Abp.slnx`），共 34 个 `.cs` 文件、约 3600 行（不含 `obj/`）。

| 目录 | 内容 | 对应文档 |
|---|---|---|
| `Volo/Abp/SqlSugar/` | `IAbpSqlSugarDbContext`、`AbpSqlSugarDbContext`、`ISqlSugarDbContextProvider<>`、`SqlSugarDbContextCreationContext`、`AbpSqlSugarModule` | 01 |
| `Volo/Abp/SqlSugar/Clients/` | `IAbpSqlSugarClientFactory` / `AbpSqlSugarClientFactory`（共享连接与事务注入、强制主库） | 01 |
| `Volo/Abp/Uow/SqlSugar/` | `UnitOfWorkSqlSugarDbContextProvider<>`、`SqlSugarDatabaseApi`（无 SaveChanges）、`SqlSugarTransactionApi`（属主/参与方） | 01 |
| `Volo/Abp/Domain/Repositories/SqlSugar/` | `SqlSugarRepository<,>` / `<,,>`、`SqlSugarRepositoryFilterer`、`SqlSugarDomainEventCollector`、`SqlSugarConcurrencyStampSnapshot`、`SqlSugarRepositoryExtensions` | 02/03/04/05/06 |
| `Volo/Abp/SqlSugar/Linq/` | `SqlSugarQueryable<>`、`SqlSugarQueryProvider`（白名单链式翻译）、`SqlSugarQueryPipeline`、`SqlSugarAsyncQueryableProvider`（`IAsyncQueryableProvider` 全方法） | 02 |
| `Volo/Abp/SqlSugar/DependencyInjection/` | 注册选项、`AbpSqlSugarOptions` / `AbpSqlSugarEntityOptions<>`、`SqlSugarRepositoryRegistrar` | 01/02 |
| `Microsoft/Extensions/DependencyInjection/` | `AddAbpSqlSugarDbContext<TDbContext>()` | 01 |
| `Volo/Abp/SqlSugar/DistributedEvents/` | Outbox/Inbox 记录实体、`SqlSugarDbContextEventOutbox/Inbox`、`UseSqlSugar<TDbContext>()`、`ConfigureSqlSugarEventBoxes()`（模块已调用） | 06 |

**验证状态**：
- [x] `dotnet build src/Volo.Abp.SqlSugar/Volo.Abp.SqlSugar.csproj` 通过，0 错误（含 `WarningsAsErrors=Nullable`）。
- [x] **Sqlite 集成测试已跑通**：`test/Volo.Abp.SqlSugar.Tests`（已挂载 `Volo.Abp.slnx`），`dotnet test` 结果 `失败: 0，通过: 42，已跳过: 0，总计: 42`。每个用例使用独立临时 Sqlite 文件库（CodeFirst 建表），测试宿主通过 `SetAbpApplicationCreationOptions` 调用 `UseAutofac()` 以启用 ABP 拦截器（否则 `[UnitOfWork]` 不生效），覆盖：
  - UOW（7）：UOW 外异常、事务提交/回滚、client 复用、跨上下文共享事务、非事务 UOW；
  - 仓储（6）：CRUD、批量、动态排序与非法排序、`DeleteAsync(predicate)` / `DeleteDirectAsync`；
  - 软删除（2）、多租户（3）：`Disable<ISoftDelete>` / `Disable<IMultiTenant>`、host 与租户隔离、非多租户实体；
  - 审计与并发（3）：审计字段、实体版本、过期并发戳抛 `AbpDbConcurrencyException`；
  - LINQ（5）：白名单链式操作与投影、同步/异步一致性、白名单外抛 `NotSupportedException`、过滤器在 LINQ 路径生效；
  - 领域事件（4）：实体创建/更新/删除事件、同实体去重、聚合根事件只发一次、回滚不发布；
  - Outbox/Inbox（5）：Enqueue/查询/删除、Inbox 状态机与幂等、回滚不落盒。
  - 自动提交（6，`Uow/SqlSugarUnitOfWorkAutoCommit_Tests.cs` + `Uow/AutoCommitDemoServices.cs`）：**全程不调用 `CompleteAsync`**，验证 `[UnitOfWork]` 正常返回自动提交、异常回滚、手动 Begin 不 Complete 的对照、嵌套 UOW 仅最外层提交、跨上下文一起提交/回滚；判断依据为独立 Sqlite 连接可见性 + 「方法返回前探针=0、返回后=1」的提交时刻证据 + `IUnitOfWorkManager.Current` 状态。
- 由测试驱动修复的实现问题：仓储构造函数注入 `LazyServiceProvider`（ABP 约定式 DI 必需）、空串并发戳初始化、LINQ 投影后聚合执行、Outbox/Inbox 记录静态成员被误映射为列、Inbox 状态字段持久化。
- [ ] 未覆盖：实体分布式事件自动写 Outbox 的端到端路径（Outbox/Inbox 本身已做 API 级测试）；Sqlite 以外的数据库（SqlServer/MySQL/PG/Oracle）仍需按各篇验证清单实测，尤其是共享事务赋值、`IS NULL`/接口转换表达式、批量与并发 SQL 方言。
- 包引用：`SqlSugarCore 5.1.4.222`（与 `D:/Development/repo/Orm/SqlSugar` 同版本线），版本条目已加入仓库上层 `Directory.Packages.props` 中央包清单（`Microsoft.Data.Sqlite` 当前为 10.0.16）；可切换为 SqlSugar 源码 `ProjectReference` 以便调试。

## 7. 全局验证清单（各篇另有细化）

- [ ] UOW 外调用 provider 抛 `AbpException`；代理容器（`UseAutofac`）下仓储方法由拦截器自动开启 UOW，不抛异常（与 EF Core 行为一致，见 01 篇 §3 注记）。
- [ ] 同一 UOW 内两次 `GetDbContextAsync` 返回同一 client；异常路径 `RollbackAsync` 后数据库无残留数据。
- [ ] 同一 UOW 内两个不同 `DbContext` 类型、同一连接串时共享同一事务，任一处写失败整体回滚。
- [ ] 非事务 UOW（如 HTTP GET 默认）下不开启事务，写操作自动提交。
- [ ] `GetQueryableAsync()` 的白名单 LINQ 操作全部生成参数化 SQL；白名单外方法抛出带明确信息的 `NotSupportedException`，而不是产生错误 SQL。
- [ ] `IDataFilter.Disable<ISoftDelete>()` / `Disable<IMultiTenant>()` 作用域内过滤失效，作用域外恢复。
- [ ] 软删除不物理删除行，`DeletionTime`/`DeleterId` 正确；`DeleteDirectAsync` 物理删除且不发事件。
- [ ] 并发戳冲突抛 `AbpDbConcurrencyException`；事件在 `Commit` 前发布，事件处理器异常导致整体回滚。
- [ ] 跨不同租户连接串的写入不承诺原子性（与 EF Core 一致，无 `TransactionScope`）。
