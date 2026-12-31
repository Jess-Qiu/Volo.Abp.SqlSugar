# Volo.Abp.SqlSugar 示例项目（Sqlite 控制台演示）

一个**不依赖任何外部服务**的可运行示例：ABP 控制台应用 + `Volo.Abp.SqlSugar` 适配层 + Sqlite 文件数据库，演示 ABP DDD 领域抽象在 SqlSugar 上的完整用法。

## 运行

```bash
dotnet run --project example/Volo.Abp.SqlSugar.Example/Volo.Abp.SqlSugar.Example.csproj
```

- 每次运行自动删除并重建 `bin/Debug/net10.0/warehouse-demo.db`，表结构由 SqlSugar `CodeFirst.InitTables` 创建（**不涉及任何 EF Core 迁移**）。
- 运行结束后数据库文件保留，可用 Sqlite 工具打开，验证软删除行仍在库中（`Warehouses.IsDeleted = 1`）。

## 演示步骤与对应能力

| 步骤 | 演示内容 | 关键代码位置 |
|---|---|---|
| 1 | `[UnitOfWork]` 内同一事务写入仓库与库存；创建审计字段、Guid 主键、并发戳自动赋值；创建领域事件在提交前发布 | `WarehouseDemoService.CreateWarehouseWithStockAsync` |
| 2 | 更新时 `LastModificationTime`、`EntityVersion`、新并发戳自动维护 | `WarehouseDemoService.RenameAsync` |
| 3 | LINQ 白名单（`Where` + `OrderBy` + `Select`）+ `IAsyncQueryableProvider` 异步执行 | `WarehouseDemoService.SearchNamesAsync` |
| 4 | 多租户：`ICurrentTenant.Change` 切换租户，共享库下按 `TenantId` 过滤（host / 租户A / 租户B 互不可见） | `Program.cs` 第 4 节 |
| 5 | 软删除：默认查询不可见；`IDataFilter.Disable<ISoftDelete>()` 查询回收站；`EntityDeletedEventData<T>` 实体事件 | `WarehouseDemoService.DeleteAsync` / `GetRecycleBinAsync` |
| 6 | 业务异常导致整个工作单元回滚，数据库无残留 | `WarehouseDemoService.CreateThenThrowAsync` |
| 7 | 乐观并发：两个 UOW 各读一次同一行，过期并发戳更新抛 `AbpDbConcurrencyException` | `WarehouseDemoService.DemonstrateConcurrencyConflictAsync` |

预期输出（节选）：

```text
1. 创建工作单元：同一事务写入仓库与库存
    [领域事件] 仓库已创建: WH-001 / 深圳中心仓
    EntityVersion   = 0
2. 更新：审计字段、实体版本与并发戳自动维护
    EntityVersion       = 1
4. 多租户：共享库下的 TenantId 过滤
    宿主（TenantId=null）仓库数 = 1
    租户A（...）仓库数 = 1
    租户B（无任何数据）仓库数 = 0
5. 软删除与回收站
    Disable<ISoftDelete> 后可查到已删除数据 1 条
7. 乐观并发：过期并发戳更新被拒绝
    已按预期抛出 AbpDbConcurrencyException，过期数据未覆盖第一次修改。
```

## 文件导览

| 文件 | 作用 |
|---|---|
| `WarehouseDemoModule.cs` | 模块定义：`DependsOn(AbpSqlSugarModule)`、配置连接串、`AddAbpSqlSugarDbContext` |
| `WarehouseDbContext.cs` | 逻辑数据库上下文：`[ConnectionStringName("Default")]` + `DbType.Sqlite` + 实体集合 |
| `Warehouse.cs` | 聚合根：多租户、软删除、全审计、并发戳、实体版本、领域事件；可空列用 `[SugarColumn(IsNullable = true)]` |
| `StockItem.cs` | 简单实体（非多租户、非软删除） |
| `WarehouseDemoService.cs` | 应用服务：`[UnitOfWork]` + `virtual` 方法 + `IUnitOfWorkEnabled`（UOW 拦截生效的三个条件） |
| `Program.cs` | 启动 ABP 应用、CodeFirst 建表、订阅本地事件、按步骤演示并打印结果 |

## 迁移到自己项目的最小步骤

1. 引用 `src/Volo.Abp.SqlSugar`（或打包后的 `Volo.Abp.SqlSugar`）。
2. 模块添加 `[DependsOn(typeof(AbpSqlSugarModule))]`，并调用：
   ```csharp
   context.Services.AddAbpSqlSugarDbContext<YourDbContext>(o => o.AddDefaultRepositories());
   ```
3. 继承 `AbpSqlSugarDbContext`，指定 `DbType`（SqlServer / MySQL / PostgreSQL / Oracle / Sqlite…）与实体集合，用 `[ConnectionStringName("YourConnectionName")]` 关联 `AbpDbConnectionOptions` 中的连接串。
4. 实体注意 SqlSugar 与 ABP 的映射差异：
   - 主键：`[SugarColumn(IsPrimaryKey = true)]`；ABP `Entity<TKey>.Id` 是 `protected set`，直接实现 `IEntity<TKey>` 接口（如本示例）通常比继承 ABP 基类更省事；若继承基类，需要为主键重写公共映射并自行实现 `IKeyedObject.GetObjectKey()`。
   - 可空列（`Guid?`、`DateTime?`）：显式 `[SugarColumn(IsNullable = true)]`，否则 CodeFirst 建表会生成 `NOT NULL` 导致宿主（`TenantId = null`）插入失败。
   - 租户字段：`EntityHelper.TrySetTenantId(this)` 可在 POCO 构造函数中复刻 ABP 基类行为。
5. 应用服务方法与 EF Core 写法一致：`IRepository<TEntity, TKey>`、`[UnitOfWork]`、`IDataFilter`、`ICurrentTenant`、`IAuditPropertySetter` 均无需改变。复杂查询（Join/GroupBy/子查询）使用 `ISqlSugarRepository<TEntity>.GetSugarQueryableAsync()` 原生逃生舱。

## 注意事项

- 本示例使用 Sqlite；其他数据库方言（共享事务、`IS NULL`、批量与并发 SQL）请按 [核心能力适配文档](../../docs/README.md#0-文档导航按目录分类) 各篇「验证清单」实测后再用于生产。
- 已知未覆盖：实体分布式事件自动写 Outbox 的端到端路径；Outbox/Inbox 的 API 级用法见 `test/Volo.Abp.SqlSugar.Tests/DistributedEvents`。
- 首次接入与配置说明见 [使用指南](../../docs/guide/README.md)；设计蓝图与能力对照见 [架构与落地总览](../../docs/README.md)；集成测试（42 用例）见 `test/Volo.Abp.SqlSugar.Tests`。
