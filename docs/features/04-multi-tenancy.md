# 04 多租户（IMultiTenant）适配

> 本篇结论：多租户的**运行时语义完全由 ABP 提供**（`ICurrentTenant`、`IConnectionStringResolver`、`IDataFilter`），SqlSugar 只负责「按给定连接串创建 client」与「把 `TenantId` 条件翻译成 SQL」。**不要**用 SqlSugar 的 `[Tenant(configId)]` 特性或 `ITenant.BeginTran()` 来实现 ABP 多租户路由与事务，它们分别是静态库路由和全连接事务，语义不同。

## 1. 与 ABP DDD 抽象的接口映射

| ABP 抽象 | 作用 | SqlSugar 适配点 |
|---|---|---|
| `IMultiTenant`（`Guid? TenantId`） | 标记实体按租户隔离 | 查询过滤 + 新增实体时由 `IAuditPropertySetter`/ABP 实体基类写入 `TenantId`（通常由应用层或 `AuditPropertySetter` 体系处理，适配层负责**不覆盖**该值） |
| `ICurrentTenant` / `ICurrentTenant.Change(...)` | 当前租户上下文（AsyncLocal） | 过滤条件取 `CurrentTenant.Id`；host 侧为 `null` |
| `IDataFilter<IMultiTenant>` | 多租户过滤开关 | `IsEnabled<IMultiTenant>()` 决定是否拼接条件（对齐 EF Core 的 `IsMultiTenantFilterEnabled`，支持跨租户管理场景） |
| `IConnectionStringResolver`（默认实现可被 `Volo.Abp.MultiTenancy` 的 `MultiTenantConnectionStringResolver` 替换） | 按连接串名解析当前租户连接串 | `UnitOfWorkSqlSugarDbContextProvider.ResolveConnectionStringAsync`，见 01 篇 §5.3 |
| `ConnectionStringNameAttribute` | 上下文 → 连接串名 | 同 EF Core，作用于 `AbpSqlSugarDbContext` 子类 |
| `IgnoreMultiTenancyAttribute` | 该上下文永远使用宿主连接串 | 解析时 `using (CurrentTenant.Change(null))` |
| `EntityHelper.IsMultiTenant<TEntity>()` | 实体是否多租户 | 非多租户实体在 `CurrentTenant.Change(null)` 下获取 client（对齐 `EfCoreRepository.GetDbContextAsync`） |
| `MultiTenancySides` / `ReplaceDbContext` | 宿主/租户库模型分离与上下文替换 | 复用 `AbpCommonDbContextRegistrationOptions.ReplaceDbContext`，可选实现 `ISqlSugarDbContextTypeProvider`（对齐 `EfCoreDbContextTypeProvider`） |

## 2. 支持的两种部署模式

| 模式 | 数据隔离方式 | 适配层实现 | 事务语义 |
|---|---|---|---|
| **共享库 / 共享 Schema** | 行级 `TenantId` 过滤 | `ApplyDataFilters` 追加 `TenantId = 当前租户`（host：`TenantId IS NULL`） | 单连接串 → 单事务，跨租户写入由 `Disable<IMultiTenant>` 显式开启，风险由应用层控制 |
| **租户独立数据库** | 每租户连接串不同 | 同一 `DbContext` 类型按连接串 hash 生成不同 client / databaseApi / transactionApi | 不同租户库为不同本地事务，**不保证跨库原子性**（与 EF Core 相同，无 `TransactionScope`） |
| 混合（host 共享库 + 部分租户独立库） | 由 `IConnectionStringResolver` 返回结果决定 | 无需特殊处理：解析结果相同则共享 client，不同则独立 | 同上 |

> 租户独立库的**建库与迁移**不在本篇范围（EF Core 侧由 `EfCoreRuntimeDatabaseMigratorBase` / `EfCoreDatabaseMigrationEventHandlerBase` + `TenantCreatedEto` 完成；SqlSugar 侧可用 `CodeFirst` 自建等价基类，属于独立工作项）。

## 3. SqlSugar 集成点

| 能力 | API | 用法与限制 |
|---|---|---|
| 多连接配置 | `ConnectionConfig.ConfigId`（`object`） | 建议 `ConfigId = ConnectionStringName`（或 `租户Id:连接串名`），仅作标识；实际路由由 ABP 连接串解析决定 |
| 多库客户端（可选） | `ITenant.AddConnection(config)` / `GetConnection(configId)` / `GetConnectionScope(configId)` / `IsAnyConnection(configId)`（`Interface/ITenant.cs`） | 仅作为「固定多库连接工厂」使用；不要在 UOW 内使用其事务方法 |
| 静态库路由特性（不用于 ABP 租户路由） | `[Tenant(configId)]`（`Entities/Mapping/SugarMappingAttribute.cs:223`）、`QueryableWithAttr<T>()` / `InsertableWithAttr` 等 | configId 是**编译期常量**，无法表达运行时 `ICurrentTenant.Id`，混用会导致「代码看似按租户路由，实际固定库」 |
| 跨库查询（谨慎） | `ISugarQueryable<T>.CrossQuery<T2>(configId)` | 跨库 Join 绕过 ABP 租户过滤与事务边界，原则上禁止在领域层使用 |
| 实体/表映射 | `[SugarTable]`、`[SugarColumn]`、`ConfigureExternalServices.EntityNameService` / `EntityService` | `TenantId` 列名、可空性、索引在此配置；建议 `TenantId` 加索引（与 `IsDeleted` 组合作常用过滤） |

## 4. 关键实现

### 4.1 租户过滤（共享库）

```csharp
// SqlSugarRepositoryFilterer 中，紧接软删除条件之后（见 03 篇）
if (typeof(IMultiTenant).IsAssignableFrom(typeof(TEntity)) &&
    DataFilter.IsEnabled<IMultiTenant>())
{
    var tenantId = CurrentTenant.Id;   // host 为 null
    var p = Expression.Parameter(typeof(TEntity), "e");
    var left = Expression.Property(Expression.Convert(p, typeof(IMultiTenant)), nameof(IMultiTenant.TenantId));
    Expression body = tenantId.HasValue
        ? Expression.Equal(left, Expression.Constant(tenantId, typeof(Guid?)))
        : Expression.Equal(left, Expression.Constant(null, typeof(Guid?)));   // 生成 TenantId IS NULL
    query = query.Where(Expression.Lambda<Func<TEntity, bool>>(body, p));
}
```

要点：
- host 端必须翻译成 `TenantId IS NULL` 而不是 `= NULL`；`Expression.Equal(..., Constant(null))` 是否被 SqlSugar 生成 `IS NULL` 需要实测，不满足时用 `Where("TenantId IS NULL")` 兜底。
- 与 EF Core 的语义一致：过滤表达式为 `!IsMultiTenantFilterEnabled || TenantId == CurrentTenantId`，即**过滤器禁用时跨租户可见**。
- `MongoDbRepositoryFilterer` 未检查 `IDataFilter.IsEnabled<IMultiTenant>()`（始终过滤），而 EF Core 检查；本适配层**以 EF Core 语义为准**，避免无法做跨租户管理。

### 4.2 非多租户实体强制宿主连接

```csharp
protected virtual Task<IAbpSqlSugarDbContext> GetDbContextForEntityAsync()
{
    // 对齐 EfCoreRepository.GetDbContextAsync：
    // 多租户上下文里的非 IMultiTenant 实体（如字典、全局配置）必须读宿主库。
    if (!EntityHelper.IsMultiTenant<TEntity>())
    {
        using (CurrentTenant.Change(null))
        {
            return DbContextProvider.GetDbContextAsync();
        }
    }
    return DbContextProvider.GetDbContextAsync();
}
```

### 4.3 独立库下的 client 与事务隔离

复用 01 篇 key 规则即可自然成立：

```text
dbKey = "{DbContextType.FullName}_{SHA256(connectionString)}"
txKey = "SqlSugar_{SHA256(connectionString)}"
```

- 租户 A 与租户 B 连接串不同 → 不同 client、不同 `SqlSugarTransactionApi`，互不影响。
- 同一 UOW 内 `CurrentTenant.Change(tenantB)` 后再访问仓储：解析出不同连接串 → 新的 client/事务，**不会**复用租户 A 的连接（这是 key 含连接串 hash 的核心价值，禁止改成只按类型缓存）。
- 同一 UOW 内两个租户库的写入顺序提交，第二个提交失败不会回滚第一个；需要 Saga/补偿或 Outbox 最终一致，文档必须向应用层明示。

### 4.4 `IgnoreMultiTenancy` 与宿主/租户上下文替换

- 上下文标 `[IgnoreMultiTenancy]`（如日志、认证、权限共享库）：解析连接串时 `CurrentTenant.Change(null)`，并且查询侧**不**拼接 `TenantId`（这些实体通常不实现 `IMultiTenant`，自然满足）。
- 若项目区分「宿主模型 / 租户模型」（EF Core 的 `modelBuilder.SetMultiTenancySide(...)` 与 `ReplaceDbContext`），SqlSugar 适配层提供可选 `ISqlSugarDbContextTypeProvider`：按 `ICurrentTenant.GetMultiTenancySide()` 返回替换后的上下文类型，再交给 provider；不需要时可以不实现，保持简单。

## 5. 关键配置

```csharp
// 1) 连接串：宿主默认 + 租户覆盖（ABP 标准配置，SqlSugar 无感）
"ConnectionStrings": {
  "Default": "Server=...;Database=HostDb;...",
  "Wms":     "Server=...;Database=WmsSharedDb;..."
}

// 2) 上下文
[ConnectionStringName("Wms")]
public class WmsDbContext : AbpSqlSugarDbContext
{
    public override DbType DbType => DbType.SqlServer;   // SqlSugar 必须显式指定
    public override IReadOnlyList<Type> GetEntityTypes() =>
        new[] { typeof(Warehouse), typeof(InboundOrder), typeof(GlobalDict) };
}

// 3) 租户独立库：由 ABP ITenantStore（配置节 Tenants、租户管理模块数据库或扩展包
//    Volo.Abp.SqlSugar.MultiTenancy 的 SqlSugar 租户注册表）提供租户连接串，
//    MultiTenantConnectionStringResolver 会在 ICurrentTenant 有值时返回租户库连接串。

// 4) 推荐：租户过滤字段与索引
public abstract class AbpTenantEntity : Entity<Guid>, IMultiTenant, ISoftDelete
{
    public virtual Guid? TenantId { get; set; }
    public virtual bool IsDeleted { get; set; }
    // [SugarColumn] 映射与 (TenantId, IsDeleted) 组合索引按数据库建立
}
```

## 6. 事务与生命周期

- 过滤条件在**每次构建查询时**读取 `ICurrentTenant.Id` 与 `IDataFilter` 状态，不在 client 创建时固化；同一 client 在 `CurrentTenant.Change` 后的新查询会携带新租户条件（共享库模式下尤其重要）。
- 独立库模式下 `CurrentTenant.Change` 会触发新 client；旧 client 仍在原 UOW 缓存中，随 UOW 结束统一释放。
- 后台作业/消息消费中若无 `ICurrentTenant`（host 上下文），共享库查询只会看到 `TenantId IS NULL` 的数据；处理租户数据必须显式 `using (CurrentTenant.Change(tenantId))`，与 EF Core 一致。

## 7. 异常与边界处理

| 场景 | 处理 |
|---|---|
| 租户连接串未配置/解析失败 | 让 `IConnectionStringResolver` 的异常原样抛出，**不要**回退到宿主连接串（防串租户数据） |
| 共享库中 `TenantId` 为 null 的实体写入 | 由应用层/ABP 审计体系保证赋值；适配层在 `InsertAsync` 可做防御性检查：`IMultiTenant` 实体在租户上下文下 `TenantId == null` 时记录警告或按项目约定抛出，避免写入 host 数据 |
| `Disable<IMultiTenant>()` | 仅影响过滤，不改变连接串；独立库模式下禁用过滤器**不会**让你看到其他租户库的数据（需要 `CurrentTenant.Change`），文档须明确这一差异 |
| 原生 SQL / Join / `CrossQuery` | 不受 `ApplyDataFilters` 保护，必须显式 `TenantId` 条件；`CrossQuery` 原则上禁用 |
| 非 `IMultiTenant` 实体 | 强制宿主连接（§4.2），且不加租户条件 |
| 缓存 | 任何基于查询结果的二级缓存 key 必须包含租户 Id 与连接串；SqlSugar 的 `IsCache/CacheTime`（`ISugarQueryable`）默认不含 ABP 租户维度，跨租户场景禁用或自行扩展 `ICacheService` |
| 分库分表（`SplitTable`） | 与租户维度正交；若按租户分表，需要自定义 `ISplitTableService` 并保证与 `ICurrentTenant` 一致 |

## 8. 兼容性与验证要点

- [ ] 共享库：租户 A 的 CRUD 全部带 `TenantId = A`；租户 B 不可见；host 仅见 `TenantId IS NULL`。
- [ ] `Disable<IMultiTenant>()` 内可跨租户查询（管理端），退出后恢复；与 `Disable<ISoftDelete>` 叠加时两个条件都能正确移除。
- [ ] 独立库：租户 A/B 分别落在不同数据库；UOW 内 `CurrentTenant.Change(B)` 后写 B 库；A 库未受影响。
- [ ] 跨租户库写入在同一 UOW 中按顺序提交，文档与代码评审确认无「跨库原子性」误用。
- [ ] 非多租户实体（如全局字典）在租户上下文中仍读写宿主库。
- [ ] `[IgnoreMultiTenancy]` 上下文始终使用宿主连接串。
- [ ] `TenantId IS NULL` 与 `Guid?` 比较的 SQL 在目标数据库正确（重点：MySQL/Oracle 的空值与布尔/Guid 映射）。
- [ ] `InsertAsync` 时 `TenantId` 不被适配层覆盖为 null 或旧租户值（检查 `AuditPropertySetter` 调用顺序与实体赋值顺序）。
- [ ] 后台任务中未设置 `ICurrentTenant` 时的行为符合预期（默认 host），并已有显式 `CurrentTenant.Change` 的用法规范。
