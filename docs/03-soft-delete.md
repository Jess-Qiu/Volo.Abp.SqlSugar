# 03 软删除（ISoftDelete）适配

> 本篇结论：软删除由**仓储层**完整实现，分两半——读路径在查询构建时追加 `IsDeleted = false` 条件（含 `IDataFilter` 开关），写路径把「删除」翻译成「按主键 + 并发戳的 UPDATE」。**不建议**把 SqlSugar 的 `Deleteable<T>().IsLogic()` 作为主实现：它内部使用 `DateTime.Now`（绕过 ABP `IClock`）、不写入 `DeleterId`、不处理并发戳，且会临时修改连接级共享配置 `MoreSettings.IsAutoUpdateQueryFilter`。

## 1. 与 ABP DDD 抽象的接口映射

| ABP 抽象 | 位置 | SqlSugar 适配职责 |
|---|---|---|
| `ISoftDelete`（`IsDeleted`） | `src/Volo.Abp.Core/Volo/Abp/ISoftDelete.cs` | 实体直接实现该接口；SqlSugar 按属性映射为 `bit/boolean` 列 |
| `IHasDeletionTime` / `IDeletionAuditedObject`（`DeletionTime`、`DeleterId`） | ABP 审计接口 | 软删除时由 `IAuditPropertySetter.SetDeletionProperties` 赋值 |
| `IDataFilter` / `IDataFilter<ISoftDelete>` | `Volo.Abp.Data` | `IsEnabled<ISoftDelete>()` 决定是否追加过滤；`using (DataFilter.Disable<ISoftDelete>())` 支持回收站/管理端查询 |
| `IEntityChangeEventHelper.PublishEntityDeletedEvent` | `Volo.Abp.Ddd.Domain` | 软删除与物理删除都发 Deleted 事件（与 EF Core 一致） |
| `UnitOfWorkItemNames.HardDeletedEntities`（`"AbpHardDeletedEntities"`） | `src/Volo.Abp.Ddd.Domain/.../UnitOfWorkItemNames.cs` | `RepositoryExtensions.HardDeleteAsync(...)` 会把实体放入该 UOW 集合；适配层删除前必须检查，命中则**物理删除**（对应 EF Core `AbpDbContext.IsHardDeleted`） |
| `AbpDbConcurrencyException` | `src/Volo.Abp.Data` | 软删除 UPDATE 影响行数为 0 时抛出 |

EF Core 参照：`AbpDbContext.ApplyAbpConceptsForDeletedEntity`（`src/Volo.Abp.EntityFrameworkCore/.../AbpDbContext.cs:706-744`）会 `entry.Reload()` 后恢复并发戳与 ExtraProperties，再置 `IsDeleted = true` 并写删除审计。SqlSugar 没有 ChangeTracker 与 Reload，**不需要 Reload**：仓储拿到的实体本身就携带当前值，直接改写属性再 UPDATE 即可。

## 2. 职责边界

- **负责**：`ISoftDelete` 实体的查询过滤、删除改更新、删除审计字段、硬删除通道、删除事件。
- **不负责**：Join/原生 SQL 中的过滤（见 §6）、跨表级联软删除（ABP 本身也不做数据库级联软删除；EF Core 依赖 `CascadeDeleteTiming` 的跟踪级联在 SqlSugar 不存在，需要应用层显式处理聚合内子实体）、回收站还原 API（可由应用层 `Disable<ISoftDelete>` 查询后 `UpdateAsync` 实现）。

## 3. SqlSugar 集成点

| 机制 | API | 说明 |
|---|---|---|
| 条件更新 | `client.Updateable(entity)` / `Updateable<T>().SetColumns(...)` / `.Where(...)` / `ExecuteCommandAsync()` | 软删除主路径 |
| 物理删除 | `client.Deleteable(entity)` / `Deleteable<T>().Where(predicate).ExecuteCommandAsync()` | 硬删除与 `DeleteDirectAsync` |
| 全局过滤（备选） | `client.QueryFilter.AddTableFilter<ISoftDelete>(it => it.IsDeleted == false)`（`Abstract/FilterProvider/FilterProvider.cs` 的 `AddTableFilter<T>`，支持以接口类型为键）；查询上可用 `ClearFilter<ISoftDelete>()` / `ClearFilter()` 移除 | 与 ABP `IDataFilter` 作用域语义不同，见 §4.3 |
| 更新/删除是否套用全局过滤器 | `ConnectionConfig.MoreSettings.IsAutoUpdateQueryFilter` / `IsAutoDeleteQueryFilter`（`Entities/ConnMoreSettings.cs:30-31`） | **建议都设为 false**，过滤条件由适配层显式控制，避免 UPDATE/DELETE 被隐式拼接条件 |
| 逻辑删除快捷方式（不采用为主路径） | `Deleteable<T>().IsLogic()` → `LogicDeleteProvider<T>.ExecuteCommandAsync(logicFieldName, deleteValue, deleteTimeFieldName, ...)`（`Abstract/DeleteProvider/LogicDeleteProvider.cs`） | 字段名约定 `IsDelete/IsDeleted`；`deleteTimeFieldName` 用 `DateTime.Now`；内部临时切换 `IsAutoUpdateQueryFilter` 再还原 |
| 原生条件兜底 | `ISugarQueryable<T>.Where(string whereString, object parameters = null)`（`Interface/IQueryable.cs:93`） | 当接口转换表达式无法被 SqlSugar 翻译时使用 |

## 4. 关键实现

### 4.1 读路径过滤器

```csharp
public class SqlSugarRepositoryFilterer : ITransientDependency
{
    protected IDataFilter DataFilter { get; }
    protected ICurrentTenant CurrentTenant { get; }

    public virtual ISugarQueryable<TEntity> ApplyDataFilters<TEntity>(ISugarQueryable<TEntity> query)
        where TEntity : class, IEntity
    {
        if (typeof(ISoftDelete).IsAssignableFrom(typeof(TEntity)) &&
            DataFilter.IsEnabled<ISoftDelete>())
        {
            query = query.Where(BuildNotDeletedExpression<TEntity>());
        }

        if (typeof(IMultiTenant).IsAssignableFrom(typeof(TEntity)) &&
            DataFilter.IsEnabled<IMultiTenant>())                    // 与 EF Core 一致，支持 Disable<IMultiTenant>
        {
            query = query.Where(BuildTenantExpression<TEntity>(CurrentTenant.Id)); // 见 04 篇
        }
        return query;
    }

    private static Expression<Func<TEntity, bool>> BuildNotDeletedExpression<TEntity>()
    {
        // e => ((ISoftDelete)e).IsDeleted == false
        var p = Expression.Parameter(typeof(TEntity), "e");
        var body = Expression.Equal(
            Expression.Property(Expression.Convert(p, typeof(ISoftDelete)), nameof(ISoftDelete.IsDeleted)),
            Expression.Constant(false));
        return Expression.Lambda<Func<TEntity, bool>>(body, p);
    }
}
```

> **必须实测**：`Expression.Convert(e, typeof(ISoftDelete))` 的接口转换是否能被 SqlSugar 表达式解析器识别为列（`MongoDbRepositoryFilterer` 在 Mongo 驱动下使用同样写法）。若不支持，按优先级退化为：
> 1. 以**实体具体属性**构建表达式（`Expression.Property(p, "IsDeleted")`，要求实体类上存在该属性，ABP 常规实体都满足）；
> 2. `query.Where("IsDeleted = @isDeleted", new { isDeleted = false })` 原生条件（列名需经 `EntityMaintenance`/`[SugarColumn]` 映射解析，不能硬编码与映射不一致的列名）。
>
> 无论哪条路径，都要保证 `GetQueryableAsync()`（LINQ 适配器）与 `GetSugarQueryableAsync()`（原生）经过**同一个** `ApplyDataFilters`，避免两条读路径过滤不一致。

### 4.2 写路径：删除改更新

```csharp
public override async Task DeleteAsync(TEntity entity, bool autoSave = false, CancellationToken ct = default)
{
    var client = await GetClientAsync();

    if (entity is ISoftDelete && !IsHardDeleted(entity))
    {
        AuditPropertySetter.SetDeletionProperties(entity);   // IsDeleted=true、DeletionTime、DeleterId
        ObjectHelper.TrySetProperty(entity.As<ISoftDelete>(), x => x.IsDeleted, () => true);

        var affected = await ConcurrencyAwareUpdate(client, entity); // 复用 UpdateAsync 的同一实现（含新并发戳）
        if (affected == 0) throw new AbpDbConcurrencyException(...);
    }
    else
    {
        await client.Deleteable(entity).ExecuteCommandAsync();      // 物理 DELETE
    }

    await EntityEventDispatcher.OnDeletedAsync(entity);             // Deleted 本地/分布式事件 + 领域事件
}

protected virtual bool IsHardDeleted(TEntity entity)
{
    var set = UnitOfWorkManager.Current?.Items
        .GetOrDefault(UnitOfWorkItemNames.HardDeletedEntities) as HashSet<IEntity>;
    return set?.Contains(entity) == true;
}
```

与 EF Core 行为对齐点：
- `UpdateAsync` 一个已软删除实体时发 **Deleted** 事件而不是 Updated（EF Core 在 `PublishEventsForTrackedEntity` 中按 `IsDeleted` 判断）。
- `DeleteAsync(predicate)` 必须先查询再逐条软删除，**不允许**直接 `Deleteable<T>().Where(predicate)`，否则过滤、审计、事件全部丢失。
- `DeleteDirectAsync(predicate)` 才是唯一的批量物理删除通道，且不发送事件。

### 4.3 关于 SqlSugar 全局 `QueryFilter` 的取舍

可以作为**第二道防线**（防止绕过仓储的原生 `client.Queryable<T>()` 查到已删除数据），但必须接受以下差异并写入团队规范：

1. `QueryFilter` 挂在 `SqlSugarProvider` 实例上（`QueryFilterProvider.Context`），本适配方案中一个 UOW 一个 client，因此过滤器随 UOW 生灭；不要在多个 UOW 之间共享带过滤器的 client。
2. `IDataFilter.Disable<ISoftDelete>()` 是 ABP 的 AsyncLocal 作用域开关，SqlSugar 不知道它的存在；若启用全局过滤器，需要在 `GetSugarQueryableAsync` 中根据开关调用 `query.ClearFilter<ISoftDelete>()`，否则回收站查询会被全局过滤器再次过滤。
3. 全局过滤器对 `Updateable/Deleteable` 的影响受 `MoreSettings.IsAutoUpdateQueryFilter/IsAutoDeleteQueryFilter` 控制，软删除 UPDATE 若被自动附加 `IsDeleted = false`，会导致「还原已删除数据」等操作受影响。推荐两者均为 `false`，更新/删除条件全部由适配层显式给出。
4. **不要同时**在全局 `QueryFilter` 与 `ApplyDataFilters` 中叠加同一条件，避免 SQL 冗余与排查困难；选择「手动 Where 为主、全局过滤器可选关闭」的单一主路径。

## 5. 事务与生命周期

- 软删除 UPDATE 与同一 UOW 内其他写入共用 `SqlSugarTransactionApi`，异常时整体回滚；不存在「先删后补」的两阶段操作。
- 删除事件在 UOW `CompleteAsync` 的事件循环中发布（`Commit` 之前），事件处理器对同一实体的进一步修改仍在同一事务中（见 06 篇）。
- 实体在 UOW 结束后被标记为 `IsDeleted=true` 的内存对象仍可能被应用层持有，注意 DTO 映射时机（与 EF Core 一致）。

## 6. 异常与边界处理

| 场景 | 处理 |
|---|---|
| 软删除 UPDATE 影响行数 0 | 抛 `AbpDbConcurrencyException`（可能已被他人物理删除或并发戳变化），不要静默成功 |
| 实体同时实现 `ISoftDelete` 与 `IHasConcurrencyStamp` | 软删除必须同时旋转并发戳，否则后续「还原」会基于过期戳 |
| 非 `ISoftDelete` 实体调用 `DeleteAsync` | 直接物理删除（与 EF Core `ApplyAbpConceptsForDeletedEntity` 早退一致） |
| `HardDeleteAsync` 扩展 | 检查 `AbpHardDeletedEntities` 集合，命中即物理删除；集合同一 UOW 内有效 |
| 原生 SQL / `Ado.SqlQuery<T>` / 存储过程 | 不经过 `ApplyDataFilters`，**不过滤已删除数据**；要求调用方显式写 `WHERE IsDeleted = 0`，并在代码评审中作为检查项 |
| Join / 跨表查询 | 手动 Where 只作用于主查询根实体；被 Join 的软删除实体需要自行 `Where`（SqlSugar 原生 `QueryFilter` 可覆盖 Join 场景，若项目大量 Join 可评估启用并遵守 §4.3） |
| 分表（`SplitTable`） | 过滤与软删除更新需在各分表上执行，单独验证 |
| 数据库列默认值 | `IsDeleted` 建议非空 + 默认 false；历史数据为 NULL 时 `IsDeleted = false` 条件会漏数据，需要迁移脚本兜底 |

## 7. 兼容性与验证要点

- [ ] `ISoftDelete` 实体：`DeleteAsync` 后行仍存在，`IsDeleted/DeletionTime/DeleterId` 正确，默认查询不可见。
- [ ] `using (DataFilter.Disable<ISoftDelete>())` 内可查到已删除数据，退出作用域后恢复过滤（含嵌套 `Enable` 场景）。
- [ ] 非 `ISoftDelete` 实体不受影响；`GetAsync(id)` 对已删除实体返回 `EntityNotFoundException`（与 EF Core 一致，因为过滤先于主键查询）。
- [ ] `HardDeleteAsync` 物理删除；`DeleteDirectAsync` 物理删除且无事件。
- [ ] 软删除触发 Deleted 本地事件与（配置 `AutoEventSelectors` 后的）分布式事件；`UpdateAsync` 已删除实体同样发 Deleted。
- [ ] 并发：两个并行 UOW 同时软删除同一行，第二个抛 `AbpDbConcurrencyException`。
- [ ] 软删除 UPDATE 的 WHERE 中只包含主键与并发戳，**不被**全局过滤器额外拼接 `IsDeleted = false`（若启用了全局 QueryFilter，检查 `IsAutoUpdateQueryFilter=false` 已生效）。
- [ ] `DeleteAsync(predicate)` 命中 0 行时不抛异常、不发事件；命中多行时逐行软删除且每行都有事件（UOW 内按实体去重）。
- [ ] 原生 SQL 与 Join 场景的过滤缺口已形成书面清单并被应用层遵守。
