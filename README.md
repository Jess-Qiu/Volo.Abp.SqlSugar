<p align="center">
  <img src="docs/logo/volo-abp-sqlsugar-lockup-dark.svg" alt="Volo.Abp.SqlSugar" width="560" />
</p>

# Volo.Abp.SqlSugar

基于 **SqlSugar ORM** 的 **ABP Framework（Volo.Abp）DDD 领域抽象适配层**。在不修改 ABP 与 SqlSugar 源码的前提下，把 ABP 的工作单元、仓储、软删除、多租户、审计与领域事件体系对接到 SqlSugar，使应用服务、领域服务可以像使用 `Volo.Abp.EntityFrameworkCore` 一样使用 `IRepository<TEntity, TKey>`、`[UnitOfWork]`、`IDataFilter`、`ICurrentTenant` 等抽象。

## 主要特性

- **工作单元（UOW）与事务**：`SqlSugarClient` 纳入 ABP UOW 管理，同一 UOW 内复用上下文与共享事务；写操作即时执行 SQL，一致性由事务提交/回滚保证。支持细节见 [docs/features/01-unit-of-work.md](docs/features/01-unit-of-work.md)。
- **仓储与受限 LINQ**：完整实现 `IRepository<TEntity, TKey>` 契约，提供 `ISugarQueryable` 到 `IQueryable` 的白名单适配器与异步查询提供器（`IAsyncQueryableProvider`）。见 [docs/features/02-repository.md](docs/features/02-repository.md)。
- **软删除与数据过滤**：支持 `ISoftDelete` 查询过滤、`DeleteAsync` 删除改更新、`DeleteDirectAsync` 物理删除及 `IDataFilter.Disable<T>()` 作用域控制。见 [docs/features/03-soft-delete.md](docs/features/03-soft-delete.md)。
- **多租户**：支持 `IMultiTenant` 查询隔离及基于连接串解析的多租户数据库路由。见 [docs/features/04-multi-tenancy.md](docs/features/04-multi-tenancy.md)。可选扩展包 `Volo.Abp.SqlSugar.MultiTenancy` 提供先读 `Tenants` JSON 配置、再叠加 SqlSugar 租户表（数据库覆盖冲突项）的合并式 `ITenantStore` 实现。
- **审计与乐观并发**：自动赋值审计字段与 GUID 主键，基于 `ConcurrencyStamp` 的乐观并发校验（冲突抛 `AbpDbConcurrencyException`）。见 [docs/features/05-auditing.md](docs/features/05-auditing.md)。
- **领域事件与事件盒（Outbox/Inbox）**：实体变更事件、聚合根领域事件的收集与 UOW 提交前延迟发布，以及基于 SqlSugar 表持久化的 Outbox / Inbox。见 [docs/features/06-domain-events.md](docs/features/06-domain-events.md)。
- **SqlSugar AOP SQL 日志**：默认关闭，代码配置四项选项即可通过 `ILogger` 输出 SQL 执行前、执行后耗时与异常日志，内置参数脱敏与截断。见 [配置文档 §4.5](docs/guide/04-configuration.md#45-sqlsugar-aop-sql-日志)。

> 首次上手安装、配置、操作示例与常见问题排查见 [docs/guide/README.md 使用指南](docs/guide/README.md)；设计蓝图、与 EF Core 实现的能力对照及已知边界（如白名单 LINQ、不支持显式加载导航属性等）详见 [docs/README.md](docs/README.md)。

## 环境要求

- .NET SDK **10.0+**（目标框架 `net10.0`）
- 依赖包版本：ABP `10.7.1`、SqlSugarCore `5.1.4.222`，全部来自公共 NuGet 源 `nuget.org`

## 目录结构与解决方案项目

```text
Volo.Abp.SqlSugar/
├─ Volo.Abp.SqlSugar.slnx                     # 解决方案文件（支持 VS / Rider / dotnet CLI）
├─ Directory.Build.props                     # 公共编译与打包默认属性
├─ common.props                              # 项目版本号与 NuGet 包元数据（可打包项目导入）
├─ Directory.Packages.props                  # NuGet 中央包版本管理（CPM）
├─ docs/                                     # 文档中心与架构总览，含 guide/ 使用指南与 features/ 各能力适配文档
├─ src/
│  ├─ Volo.Abp.SqlSugar/                     # 主库（NuGet 包：Volo.Abp.SqlSugar）
│  └─ Volo.Abp.SqlSugar.MultiTenancy/        # 可选扩展库：基于 SqlSugar 租户表的 ITenantStore Provider
├─ test/
│  └─ Volo.Abp.SqlSugar.Tests/               # 基于 xUnit + Shouldly + Sqlite 的集成测试
└─ example/
   ├─ Volo.Abp.SqlSugar.Example.Shared/      # 示例共享实体与应用服务
   ├─ Volo.Abp.SqlSugar.Example/             # 控制台示例
   ├─ Volo.Abp.SqlSugar.Example.Basic/       # Web + Swagger 基础示例（端口 5101）
   ├─ Volo.Abp.SqlSugar.Example.Full/        # Web + Swagger 完整示例（端口 5102，含多租户/事件盒）
   └─ Volo.Abp.SqlSugar.Example.TenantStore/ # Web + Swagger 数据库驱动多租户 Provider 示例（端口 5103）
```

## 构建、测试与运行

```bash
# 构建解决方案
dotnet build Volo.Abp.SqlSugar.slnx

# 运行集成测试
dotnet test test/Volo.Abp.SqlSugar.Tests/Volo.Abp.SqlSugar.Tests.csproj

# 运行示例
dotnet run --project example/Volo.Abp.SqlSugar.Example/Volo.Abp.SqlSugar.Example.csproj
dotnet run --project example/Volo.Abp.SqlSugar.Example.Basic/Volo.Abp.SqlSugar.Example.Basic.csproj
dotnet run --project example/Volo.Abp.SqlSugar.Example.Full/Volo.Abp.SqlSugar.Example.Full.csproj
dotnet run --project example/Volo.Abp.SqlSugar.Example.TenantStore/Volo.Abp.SqlSugar.Example.TenantStore.csproj
```

## 开发约定

引用结构、公共属性与版本继承、NuGet 中央包版本管理及提交规范等约定，统一维护在 [AGENTS.md](AGENTS.md) 中。
