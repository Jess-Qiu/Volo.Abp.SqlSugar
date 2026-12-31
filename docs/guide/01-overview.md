# 01 项目简介

> 所属系列：[使用指南](./README.md) ｜ 下一篇：[02 环境依赖与安装](./02-installation.md)

`Volo.Abp.SqlSugar` 是一个基于 **SqlSugar ORM** 的 **ABP Framework（Volo.Abp）DDD 领域抽象适配层**。它不要求修改 ABP 或 SqlSugar 源码，而是把 SqlSugar 的客户端与 SQL 执行能力接入 ABP 的仓储、工作单元（UOW）、软删除、多租户、审计和领域事件体系。

接入后，应用服务和领域服务可以继续按 ABP 的习惯注入 `IRepository<TEntity, TKey>`、声明 `[UnitOfWork]`、使用 `IDataFilter` / `ICurrentTenant`，底层由 SqlSugar 执行 SQL。

### 1.1 核心能力概览

- **工作单元与事务**：`SqlSugarClient` 纳入 ABP UOW 管理；同一 UOW 内复用客户端，多个上下文在连接串相同时共享同一事务。
- **仓储与受限 LINQ**：实现 ABP `IRepository` 常用契约，提供白名单式 `IQueryable` 适配器与异步查询提供器（`IAsyncQueryableProvider`），并支持原生 SqlSugar 查询逃生舱。
- **软删除与数据过滤**：自动拼接 `ISoftDelete` 过滤条件，支持 `DeleteAsync` 软删除、`DeleteDirectAsync` 物理删除以及 `IDataFilter.Disable<T>()` 作用域控制。
- **多租户**：支持 `IMultiTenant` 租户隔离、共享库 `TenantId` 过滤，以及基于连接串解析的多租户独立数据库路由。
- **审计与乐观并发**：自动填充 GUID 主键与审计字段，维护 `EntityVersion`，基于 `ConcurrencyStamp` 做乐观并发控制。
- **领域事件与事件盒**：支持实体变更事件、聚合根领域事件的收集与 UOW 提交前发布，以及基于 SqlSugar 数据表持久化的 Outbox / Inbox。

### 1.2 与 ABP EF Core 实现的主要差异

| 对比项 | 本项目（SqlSugar 适配） | 需要开发者注意的点 |
|---|---|---|
| 写操作时机 | 调用 `InsertAsync`/`UpdateAsync`/`DeleteAsync` 立即执行 SQL | 事务未提交时其他独立连接看不到数据；一致性由 UOW 事务提交/回滚保证 |
| `SaveChanges` / ChangeTracker | 无 ChangeTracker，`SaveChangesAsync` 为空操作（`SqlSugarDatabaseApi` 不实现 `ISupportsSavingChanges`） | 不要用 `CompleteAsync` 去「刷新」实体状态，SQL 已经执行 |
| `GetQueryableAsync()` 的 LINQ | 基于白名单翻译为 `ISugarQueryable` | 白名单外方法抛 `NotSupportedException`，复杂 SQL 请用 `GetSugarQueryableAsync()` |
| 软删除 / 多租户过滤 | 在仓储查询构建处显式拼接 `Where` | 不依赖 SqlSugar 全局 `QueryFilter`，`IDataFilter.Disable<T>()` 作用域立即生效 |
| 导航属性显式加载 | 不支持 `ISupportsExplicitLoading`（`Entry(...).LoadAsync`） | 使用 `Entity` 选项的 `DefaultWithDetailsFunc`（原生 `Includes`）或 `ISugarQueryable` 自行关联查询 |
| SqlSugar 自带设施 | 不复用 `SugarUnitOfWork`、`ITenant`/`[Tenant]`、`IsLogic()` 替代 ABP | 避免两套 UOW / 多租户 / 软删除语义叠加 |

### 1.3 仓库目录与进阶文档

```text
Volo.Abp.SqlSugar/
├─ Volo.Abp.SqlSugar.slnx                  # 解决方案文件
├─ Directory.Build.props                  # 公共编译属性（TargetFramework=net10.0 等）
├─ Directory.Packages.props               # 中央包版本管理（CPM），统一维护 ABP/SqlSugar 版本
├─ common.props                           # 主库 NuGet 包版本与元数据（当前版本 1.0.0）
├─ src/Volo.Abp.SqlSugar/                 # 主库（可打包 NuGet 包 Volo.Abp.SqlSugar）
├─ test/Volo.Abp.SqlSugar.Tests/          # 集成测试（xUnit + Sqlite 临时文件库，共 42 个用例）
├─ example/
│  ├─ Volo.Abp.SqlSugar.Example.Shared/   # 示例共享实体、上下文与应用服务
│  ├─ Volo.Abp.SqlSugar.Example/          # 控制台示例（7 个演示步骤）
│  ├─ Volo.Abp.SqlSugar.Example.Basic/    # Web + Swagger 基础示例（端口 5101）
│  └─ Volo.Abp.SqlSugar.Example.Full/     # Web + Swagger 完整示例（端口 5102，含多租户/事件盒）
└─ docs/
   ├─ README.md                           # 文档中心与架构总览（能力对照、全局调用链、验证清单）
   ├─ guide/                              # 使用指南系列（01~08 按主题分篇，索引见 guide/README.md）
   ├─ features/                           # 各能力详细适配设计文档（01~06）
   └─ logo/                               # 品牌 Logo 与打包图标
```

进阶设计文档（`docs/features/` 下）：

- [01-unit-of-work.md](../features/01-unit-of-work.md)：UOW 与事务桥接细节
- [02-repository.md](../features/02-repository.md)：仓储契约与 LINQ 白名单适配器
- [03-soft-delete.md](../features/03-soft-delete.md)：软删除与删除改更新
- [04-multi-tenancy.md](../features/04-multi-tenancy.md)：多租户过滤与连接串路由
- [05-auditing.md](../features/05-auditing.md)：审计、GUID 主键与并发戳
- [06-domain-events.md](../features/06-domain-events.md)：领域事件与 Outbox/Inbox

---

> [返回使用指南目录](./README.md) ｜ [下一篇：02 环境依赖与安装 →](./02-installation.md)
