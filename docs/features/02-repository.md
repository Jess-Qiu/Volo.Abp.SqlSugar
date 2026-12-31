# 02 仓储（Repository）适配

> 本篇结论：`SqlSugarRepository<TDbContext, TEntity, TKey>` 继承 ABP 的 `RepositoryBase<TEntity>`，写路径（增删改）可以完整对齐 `EfCoreRepository` 的契约；读路径的最大障碍是 **`ISugarQueryable<T>` 不实现 `IQueryable<T>`**（SqlSugar 源码中不存在 `IQueryProvider` 实现，`Abstract/QueryableProvider/QueryableProvider.cs` 声明的是 `partial class QueryableProvider<T> : QueryableAccessory, ISugarQueryable<T>`）。因此必须引入一个**白名单式 LINQ 适配器**，并提供 `GetSugarQueryableAsync()` 作为 SqlSugar 原生逃生舱。不要尝试把 `ISugarQueryable` 强转成 `IQueryable`，也不要自行实现完整表达式树转 SQL。

## 1. 与 ABP DDD 抽象的接口映射

| ABP 抽象（`src/Volo.Abp.Ddd.Domain/Volo/Abp/Domain/Repositories/`） | SqlSugar 适配 | 说明 |
|---|---|---|
| `IRepository<TEntity>` / `IRepository<TEntity,TKey>` | `SqlSugarRepository<TDbContext,TEntity>` / `<TDbContext,TEntity,TKey>` | 与 `EfCoreRepository` 相同的两个泛型形态 |
| `RepositoryBase<TEntity>` | 基类 | 构造函数传 `ProviderName = "SqlSugar"`；提供 `LazyServiceProvider`、`GuidGenerator`、`EntityChangeTrackingProvider` 等 |
| `BasicRepositoryBase<TEntity>` | 间接基类 | `CancellationTokenProvider.FallbackToProvider(...)` 统一取消令牌 |
| `IAsyncQueryableProvider`（`src/Volo.Abp.Threading/Volo/Abp/Linq/IAsyncQueryableProvider.cs`） | `SqlSugarAsyncQueryableProvider : IAsyncQueryableProvider, ISingletonDependency` | 参照 `EfCoreAsyncQueryableProvider` / `MongoDbAsyncQueryableProvider` |
| `AbpCommonDbContextRegistrationOptions` + `RepositoryRegistrarBase<TOptions>` | `AbpSqlSugarDbContextRegistrationOptions` + `SqlSugarRepositoryRegistrar` | 默认按聚合根注册；`GetEntityTypes` 来自 `IAbpSqlSugarDbContext.GetEntityTypes()` |
| `AbpEntityOptions<TEntity>.DefaultWithDetailsFunc` | `AbpSqlSugarEntityOptions<TEntity>.DefaultWithDetailsFunc : Func<ISugarQueryable<TEntity>, ISugarQueryable<TEntity>>` | 原选项的签名是 `IQueryable`，直接复用会受白名单限制，建议提供 SqlSugar 原生版本 |
| `ISupportsExplicitLoading<TEntity>` | **不实现**（或显式抛 `NotSupportedException`） | SqlSugar 无 `Entry(...).Collection/Reference.LoadAsync` 等价物 |
| `IEfCoreBulkOperationProvider` 的角色 | 不需要接口：SqlSugar 原生支持集合写入；可选封装 `ISqlSugarBulkOperationProvider` 走 `IFastest<T>` | 见 §4.3 |

## 2. 职责边界

**仓储负责**：UOW client 获取、软删除/多租户过滤拼接、审计与主键赋值、并发戳校验、实体事件与领域事件入队、`includeDetails` 处理、LINQ 白名单翻译与异步执行、异常转换。

**仓储不负责**：事务提交（UOW）、SQL 生成（SqlSugar）、领域事件发布（`IUnitOfWorkEventPublisher`）、实体变更历史存储（`IAuditingStore`）、跨仓储批量优化策略（可选 BulkProvider）。

**与 EF Core 实现的语义差异（必须在团队内文档化）**：
- 无变更跟踪：`[DisableEntityChangeTracking]`、`IsChangeTrackingEnabled`、`AsNoTrackingIf` 在 SqlSugar 下为 no-op；查询结果实体被修改后**必须显式调用 `UpdateAsync`**，UOW 结束不会自动保存。
- 无「仅 FK 变更跳过事件」「导航属性变更触发聚合根更新」逻辑：`AbpEntityChangeOptions.PublishEntityUpdatedEventWhenNavigationChanges` / `UpdateAggregateRootWhenNavigationChanges` 不支持。
- 无 `DbUpdateConcurrencyException` 自动包装，并发冲突由适配层自行检测并抛 `Volo.Abp.Data.AbpDbConcurrencyException`。

## 3. 写路径：方法级映射（可完整对齐）

| ABP 方法 | SqlSugar 实现 | 横切织入点 |
|---|---|---|
| `InsertAsync(entity, autoSave, ct)` | `client.Insertable(entity).ExecuteCommandAsync()` | 先 `CheckAndSetId`（`IEntity<Guid>` + `IGuidGenerator`）、`AuditPropertySetter.SetCreationProperties`、`SetConcurrencyStampIfNull`；成功后 `EntityChangeEventHelper.PublishEntityCreatedEvent` + 收集聚合根领域事件 |
| `InsertManyAsync(entities, ...)` | `client.Insertable(entityArray).ExecuteCommandAsync()` | 逐实体做上述赋值；事件逐实体入队（UOW 内部按实体去重，见 06 篇） |
| `UpdateAsync(entity, ...)` | `client.Updateable(entity).Where(主键与并发戳条件).ExecuteCommandAsync()` | `SetModificationProperties`、`IncrementEntityVersionProperty`、旋转 `ConcurrencyStamp`；影响行数 0 → `AbpDbConcurrencyException`；发 Updated 事件（若 `ISoftDelete.IsDeleted==true` 则发 Deleted 事件，与 EF Core 对齐） |
| `UpdateManyAsync(entities, ...)` | `client.Updateable(entityArray)...ExecuteCommandAsync()` 或分批 | 同上；任一实体冲突即抛异常并由 UOW 回滚 |
| `DeleteAsync(entity, ...)` | 软删除：`Updateable` 设置 `IsDeleted/DeletionTime/DeleterId`（详见 03 篇）；硬删除：`client.Deleteable(entity).ExecuteCommandAsync()` | `SetDeletionProperties`、发 Deleted 事件、收集领域事件 |
| `DeleteAsync(TKey id, ...)` | 先 `FindAsync(id)`，为 null 直接返回，否则走 `DeleteAsync(entity)` | 与 `EfCoreRepository` 行为一致 |
| `DeleteAsync(predicate, ...)` | **先查询后删除**：`GetSugarQueryableAsync().Where(predicate).ToListAsync()` → 逐个逻辑删除 | 与 EF Core 保持一致（为了软删除与事件，不能直接 DELETE） |
| `DeleteManyAsync(entities/ids, ...)` | ids → `Where(it => ids.Contains(it.Id)).ToListAsync()` 后批量逻辑删除 | 大批量建议分批（参数上限，见 §7） |
| `DeleteDirectAsync(predicate, ct)` | `client.Deleteable<TEntity>().Where(predicate).ExecuteCommandAsync()` | **物理 DELETE**，不触发软删除、审计、事件（`IRepository.cs` 注释语义保持一致） |
| `SaveChangesAsync(ct)`（`RepositoryBase` 保护成员） | `Task.CompletedTask`（no-op） | 无 SaveChanges 概念 |
| `autoSave` 参数 | 保留签名但**无实际作用**（SQL 已立即执行）；文档标注「由 UOW 统一提交」 | 避免误导为「每实体一次 SaveChanges」 |

### 写路径骨架

```csharp
public override async Task<TEntity> InsertAsync(
    TEntity entity, bool autoSave = false, CancellationToken cancellationToken = default)
{
    CheckAndSetId(entity);                                  // IEntity<Guid> → GuidGenerator
    AuditPropertySetter.SetCreationProperties(entity);      // CreatorId/CreationTime（IClock）
    SetConcurrencyStampIfNull(entity);

    var client = await GetClientAsync();
    await client.Insertable(entity).ExecuteCommandAsync();  // 立即 SQL，处于 UOW 事务中

    await EntityEventDispatcher.OnCreatedAsync(entity);     // IEntityChangeEventHelper + 领域事件入队
    return entity;
}

public override async Task<TEntity> UpdateAsync(
    TEntity entity, bool autoSave = false, CancellationToken cancellationToken = default)
{
    AuditPropertySetter.SetModificationProperties(entity);
    AuditPropertySetter.IncrementEntityVersionProperty(entity);

    var client = await GetClientAsync();
    var affected = await ConcurrencyAwareUpdate(client, entity);   // 见 05-auditing §5
    if (affected == 0)
    {
        throw new AbpDbConcurrencyException(
            $"The entity {typeof(TEntity).Name}({entity.GetKeys()}) was updated or deleted by another transaction.");
    }

    await EntityEventDispatcher.OnUpdatedAsync(entity);     // IsDeleted==true 时内部转发为 Deleted
    return entity;
}
```

> `autoSave=true` 时若希望保留「立即提交」语义，可在非事务 UOW 下自然成立；在事务 UOW 下**不要**擅自 `CommitTran()`，只能忽略该参数并记录调试日志，否则破坏 UOW 原子性。

## 4. 读路径：`ISugarQueryable` → `IQueryable` 适配

### 4.1 为什么不能直接返回 `ISugarQueryable`

ABP 仓储契约是 `Task<IQueryable<TEntity>> GetQueryableAsync()`，其下游包括：
- `EfCoreRepository.GetListAsync/GetCountAsync/GetPagedListAsync` 等实现中的 `ToListAsync/LongCountAsync/OrderByIf/PageBy`；
- `RepositoryAsyncExtensions` 与应用层基于 `IAsyncQueryableProvider` 的异步执行；
- 应用服务里直接的 LINQ 链式调用。

这些全部要求 `IQueryable<T>` + 可识别的 `IQueryProvider`。SqlSugar 的 `ISugarQueryable<T>` 是一套**独立的流式 API**（`Where/OrderBy/Skip/Take/Select/ToListAsync`，见 `Interface/IQueryable.cs`），不是 LINQ Provider。因此适配层只有两条路：白名单适配器（推荐）或要求上层全部改用 `ISugarQueryable`（破坏 ABP 应用层契约，不推荐）。

### 4.2 适配器结构

```csharp
public sealed class SqlSugarQueryable<T> : IQueryable<T>
{
    public Type ElementType => typeof(T);
    public Expression Expression { get; }
    public IQueryProvider Provider { get; }        // SqlSugarQueryProvider
    public IEnumerator<T> GetEnumerator() =>
        Provider.Execute<IEnumerable<T>>(Expression).GetEnumerator(); // 同步：翻译后 ToList()
}

public sealed class SqlSugarQueryProvider : IQueryProvider
{
    internal ISqlSugarClient Client { get; }
    internal SqlSugarRepositoryFilterer Filterer { get; }   // 软删除/多租户，见 03/04 篇

    public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
    {
        // 只接受「在 SqlSugarQueryable 之上的白名单方法调用」，
        // 将 lambda 原样存入操作流水线（不翻译表达式树）。
        // 非白名单节点 → NotSupportedException，提示改用 GetSugarQueryableAsync()。
    }

    public TResult Execute<TResult>(Expression expression) { /* 流水线 + 终止方法 → ISugarQueryable 执行 */ }
    internal ISugarQueryable<T> BuildSugarQuery<T>(SqlSugarQueryPipeline<T> pipeline)
    {
        var query = Client.Queryable<T>();
        query = Filterer.ApplyDataFilters(query);           // 过滤器总是最先拼接
        foreach (var op in pipeline.Operations) { /* Where/OrderBy/Skip/Take/Select/Includes */ }
        return query;
    }
}
```

**实现路线约束（重要）**：采用「**lambda 直通 + 操作流水线**」，而不是表达式树重写。`Where(e => e.Name.Contains(x))` 这样的 lambda 直接交给 `ISugarQueryable.Where(...)`，SQL 仍由 SqlSugar 生成，兼容性等同于原生 SqlSugar；适配器只负责识别 LINQ 方法名与参数位置。

### 4.3 LINQ 白名单与 SqlSugar 映射

| LINQ / ABP 用法 | `ISugarQueryable` 映射 | 支持级别 |
|---|---|---|
| `Where(Expression<Func<T,bool>>)` | `Where(expression)`（`IQueryable.cs:90`） | 支持 |
| `OrderBy/OrderByDescending(lambda)` | `OrderBy(expression)` / `OrderBy(expression, OrderByType.Desc)` | 支持 |
| `ThenBy/ThenByDescending` | 连续 `OrderBy`（SqlSugar 会合并为 ORDER BY 列表，需实测排序稳定性） | 支持（需测试） |
| `Skip(n)` / `Take(n)` | `Skip(n)` / `Take(n)`（`IQueryable.cs:139-140`） | 支持（分页方言由 SqlSugar 负责） |
| `Select(selector)` | `Select(selector)` / `ToListAsync(selector)` | 支持（投影实体/DTO；嵌套对象投影需测试） |
| `Include(navigation)`（`WithDetailsAsync(params ...)`） | `Includes(...)`（`Abstract/QueryableProvider/Includes.cs`，需实体标 `[Navigate]`） | 部分支持：未标 `[Navigate]` 时抛 `NotSupportedException` 并提示 |
| `ToList` / 枚举 | `ToList()` | 支持 |
| `First/FirstOrDefault/Single/SingleOrDefault` | `First()` / `FirstAsync()` / `Single()` / `SingleAsync()`；`FirstOrDefault` 语义用 `Take(1).ToList().FirstOrDefault()` 兜底 | 支持（注意 SqlSugar `First` 无数据时行为需实测，必要时统一走 Take(1) 兜底） |
| `Any` / `All` / `Contains` | `Any()` / `AnyAsync()`；`All` 用 `!Any(!predicate)` 或同步回退 | 部分支持 |
| `Count` / `LongCount` | `Count()` / `CountAsync()`（`IQueryable.cs:183-187`） | 支持（LongCount 用 `Convert.ToInt64` 包装） |
| `Min/Max/Sum/Average` | `MinAsync/MaxAsync/SumAsync/AvgAsync`（`IQueryable.cs:189-205`） | 支持常见数值类型，其余类型回退或拒绝 |
| `GroupBy/Join/SelectMany/Union/Distinct/OfType/Zip`、子查询、`EF.Functions` | — | **不支持**：抛 `NotSupportedException`，引导使用 `GetSugarQueryableAsync()`（SqlSugar 原生 `LeftJoin/GroupBy/Distinct` 等可直接用） |
| `OrderBy(string sorting)`（ABP `GetPagedListAsync` 的 Dynamic.Core 字符串） | **不走 LINQ 适配器**：在 `GetPagedListAsync` 覆写中调用 `ISugarQueryable.OrderBy(sorting)`（`IQueryable.cs:118`） | 支持，但**必须做排序字段白名单/标识符校验**（SqlSugar 字符串排序是 SQL 片段，存在注入面） |
| `AsNoTracking/AsTracking` | 无操作 | 忽略（无跟踪） |

### 4.4 异步查询提供器

```csharp
public class SqlSugarAsyncQueryableProvider : IAsyncQueryableProvider, ISingletonDependency
{
    public bool CanExecute<T>(IQueryable<T> queryable) =>
        queryable.Provider is SqlSugarQueryProvider;

    public Task<List<T>> ToListAsync<T>(IQueryable<T> queryable, CancellationToken ct = default)
    {
        var pipeline = ((SqlSugarQueryable<T>)queryable).Pipeline;
        var provider = (SqlSugarQueryProvider)queryable.Provider;
        return provider.BuildSugarQuery(pipeline).ToListAsync(ct);   // 原生异步 + CancellationToken
    }

    public Task<int> CountAsync<T>(IQueryable<T> q, CancellationToken ct = default) =>
        Provider(q).BuildSugarQuery(Pipeline(q)).CountAsync(ct);

    // AnyAsync/FirstAsync/SingleAsync/MinAsync/MaxAsync/SumAsync 等同理；
    // 无原生对应的方法（如 AllAsync、ContainsAsync）：
    //   方案一：改写为等价的 Any/Count 形式；
    //   方案二：明确同步回退 Task.FromResult(...)，并在文档标注「同步执行，不阻塞线程池以外的收益」。
}
```

要点：
- `CanExecute` 必须只认 `SqlSugarQueryProvider`，否则会把 EF Core / 内存查询也抢过来（ABP 内部按 `CanExecute` 选择 provider）。
- 优先使用 `ISugarQueryable` 带 `CancellationToken` 的重载，保持与 ABP `ICancellationTokenProvider` 的取消语义一致。
- 不支持的异步方法**必须显式抛异常**，不允许静默退化为同步大表查询。

### 4.5 逃生舱（推荐团队主用）

```csharp
public virtual async Task<ISugarQueryable<TEntity>> GetSugarQueryableAsync()
{
    var client = await GetClientAsync();
    return Filterer.ApplyDataFilters(client.Queryable<TEntity>());
}

public virtual async Task<ISqlSugarClient> GetClientAsync() =>
    (await DbContextProvider.GetDbContextAsync()).Client;
```

`GetQueryableAsync()` 返回 `new SqlSugarQueryable<TEntity>(provider, pipeline)`，供 ABP 应用层既有代码使用；复杂查询（Join/GroupBy/子查询/分表/跨库）一律走 `GetSugarQueryableAsync()`，保证能力不被白名单阉割。

## 5. `includeDetails` 与 `WithDetailsAsync`

| 场景 | 行为 |
|---|---|
| `GetAsync(id, includeDetails: true)` / `FindAsync` / `GetListAsync(includeDetails: true)` | 走 `WithDetailsAsync()`：优先使用 `AbpSqlSugarEntityOptions<TEntity>.DefaultWithDetailsFunc`；未配置时退化为普通查询（与 ABP `RepositoryBase.WithDetailsAsync` 默认行为一致，不自动 Include 任何导航） |
| `WithDetailsAsync(params propertySelectors)` | 逐个映射为 `Includes`；未标 `[Navigate]` 的属性抛 `NotSupportedException` |
| `EnsureCollectionLoadedAsync` / `EnsurePropertyLoadedAsync` | 不实现 `ISupportsExplicitLoading`；若业务确需，可用「按外键再查一次 + 赋值导航属性」的私有方法替代，但不冒充显式加载契约 |

```csharp
context.Services.AddAbpSqlSugarDbContext<WmsDbContext>(options =>
{
    options.Entity<Warehouse>(e =>
    {
        e.DefaultWithDetailsFunc = q => q.Includes(x => x.Areas); // 需 Warehouse.Areas 标 [Navigate]
    });
});
```

## 6. 关键配置汇总

```csharp
public class AbpSqlSugarEntityOptions<TEntity> where TEntity : IEntity
{
    public Func<ISugarQueryable<TEntity>, ISugarQueryable<TEntity>>? DefaultWithDetailsFunc { get; set; }
    public Func<string, string>? SortingFieldWhitelist { get; set; }   // 动态排序字段校验（可选）
    public int BatchSize { get; set; } = 500;                          // 批量写/IN 查询分批大小
}
```

其余配置（连接、DbType、AOP）见 01 篇；过滤器开关见 03/04 篇；并发与历史见 05 篇。

## 7. 异常与边界处理

| 场景 | 处理策略 |
|---|---|
| 白名单外 LINQ | `NotSupportedException`，消息中包含「改用 `GetSugarQueryableAsync()`」指引 |
| 泛型主键比较 `e => e.Id.Equals(id)` | 需按数据库实测翻译；失败时退化为 `InSingleAsync(id)` 或 `Where` 动态表达式构建，但不能静默生成全表扫描 |
| `FirstOrDefault` / `SingleOrDefault` 空结果 | 统一用 `Take(1)/Take(2) + ToList` 兜底，避免不同数据库下 `First()` 抛异常行为不一致 |
| `DeleteAsync(predicate)` 命中大量行 | 分批查询分批更新；单批大小受 `BatchSize` 控制；全程处于 UOW 事务内 |
| `IN` 集合过大（`DeleteManyAsync(ids)`） | 按 `BatchSize` 分批，避免 SQL 参数上限（SqlServer 2100、Oracle 1000 等） |
| 动态排序字符串 | 校验 `^[A-Za-z_][A-Za-z0-9_]*(\s+(asc|desc))?$`（逗号分隔多段），非法直接抛 `ArgumentException`；不信任前端传入的任意 SQL 片段 |
| 实体无 `[SugarColumn]` 主键映射 | 启动时校验：所有 `IEntity` 必须能被 SqlSugar 识别主键（`[SugarColumn(IsPrimaryKey=true)]` 或约定 `Id`），否则 `Update/Delete` 按主键生成 SQL 会失败 |
| `UpdateAsync` 全字段更新 | 默认与 EF Core 的全字段 `Update` 语义一致；如需部分列更新，使用 `UpdateColumns/IgnoreColumns`（以 `IUpdateable<T>` 实际签名为准），但要明确「部分更新」与并发戳、审计字段仍需包含在 SET 中 |
| 非跟踪导致的脏数据 | 同一 UOW 内「查询→修改→Update→再查询」会重新查库（没有 EF 的本地缓存），文档提示性能与一致性差异 |
| 同步枚举 `IQueryable` | 允许但标注为同步阻塞 IO；ABP 推荐异步路径 |

## 8. 兼容性与验证要点

**契约测试（建议直接复用 ABP 的仓储测试基类思路，参照 `test/Volo.Abp.EntityFrameworkCore.Tests` 与 `Volo.Abp.MongoDB` 测试）**：

- [ ] 所有 `IRepository<TEntity,TKey>` 方法的 happy path 与空结果路径。
- [ ] 每个白名单 LINQ 方法 ×（同步枚举 / `SqlSugarAsyncQueryableProvider` 异步）×（SqlServer / MySQL / PostgreSQL / Oracle / Sqlite 中实际使用的数据库）：断言结果正确且 SQL 参数化（用 `Aop.OnLogExecuting` 捕获 SQL 与 `SugarParameter[]`）。
- [ ] 白名单外方法抛出 `NotSupportedException` 而非错误 SQL。
- [ ] `GetPagedListAsync(skip, max, "Name desc")` 结果与 EF Core 版本一致；非法排序字符串被拒绝。
- [ ] `UpdateAsync` 影响行数 0 时抛 `AbpDbConcurrencyException`（构造另一连接并发修改同一行）。
- [ ] `DeleteAsync(predicate)` 触发软删除与 Deleted 事件；`DeleteDirectAsync(predicate)` 物理删除且无事件。
- [ ] `InsertManyAsync/UpdateManyAsync` 在 1000+ 实体下分批执行且事务内原子。
- [ ] `GetSugarQueryableAsync()` 与 `GetQueryableAsync()` 返回结果一致（同一过滤规则），防止两条读路径语义漂移。
- [ ] `includeDetails=true` 且配置了 `DefaultWithDetailsFunc` 时导航属性被填充；未配置时不 Include（与 ABP 默认一致）。
- [ ] `SqlSugarAsyncQueryableProvider.CanExecute` 对 EF Core / 内存 `IQueryable` 返回 false。
