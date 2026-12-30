# 06 领域事件与实体变更事件适配

> 本篇结论：事件的**发布机制完全复用 ABP**（`IEntityChangeEventHelper`、`IUnitOfWorkEventPublisher`、`UnitOfWork.CompleteAsync` 的事件循环、`AbpDistributedEntityEventOptions`、Outbox/Inbox 体系），适配层只负责两件事——**在仓储写方法成功后把实体交给 `IEntityChangeEventHelper`**，以及**把聚合根上暂存的 `IGeneratesDomainEvents` 事件转移到 UOW 队列**。与 EF Core 的唯一时序差异是：SqlSugar 的 SQL 在事件入队之前就已执行（无 SaveChanges 收集点），但事件仍在事务提交之前发布，因此「事件处理器与业务写入同事务」的保证不变。

## 1. 与 ABP DDD 抽象的接口映射

| ABP 抽象 | 现有行为（以源码为准） | SqlSugar 适配点 |
|---|---|---|
| `IEntityChangeEventHelper`（`src/Volo.Abp.Ddd.Domain/.../Events/IEntityChangeEventHelper.cs`） | `PublishEntityCreatedEvent/Updated/Deleted(object entity)` | 仓储 Insert/Update/Delete 成功后调用，**不要自己实现该接口** |
| `EntityChangeEventHelper`（默认实现） | 本地：构造 `EntityCreatedEventData<>` 等并入 `currentUow.AddOrReplaceLocalEvent(...)`，按 `EntityHelper.EntityEquals` 对同一实体去重；分布式：`AutoEventSelectors` 匹配且未被 `IgnoredEventSelectors` 忽略时，经 `IEntityToEtoMapper.Map` 后入 `AddOrReplaceDistributedEvent`；**无当前 UOW 时仅 `LogWarning` 并丢弃** | 直接复用，行为与 EF Core 完全一致 |
| `IGeneratesDomainEvents` | 聚合根上暂存 `GetLocalEvents()/GetDistributedEvents()`，EF Core 在 `SaveChanges` 中 `CreateEventReport()` 收集并 `Clear...()` | 适配层提供 `SqlSugarDomainEventCollector`，在写方法中收集 + 清空 + 入 UOW 队列 |
| `UnitOfWorkEventRecord` / `EventOrderGenerator` | 事件类型、数据、顺序号；`PublishEntityEvents` 使用 `AddOrReplaceLocalEvent/AddOrReplaceDistributedEvent` | 同样 API，保证排序与去重语义一致 |
| `IUnitOfWorkEventPublisher` + `UnitOfWork.CompleteAsync` | 先 SaveChanges → 循环发布本地/分布式事件并再次 SaveChanges → Commit | 不变；对 SqlSugar 而言两次 SaveChanges 均为 no-op |
| `AbpEntityChangeOptions`（导航变更发布、聚合根版本联动） | EF Core 专属（`PublishEntityUpdatedEventWhenNavigationChanges` 等） | **不支持**，见 §6 |
| `IEventOutbox` / `IEventInbox`、`AbpEventBusBoxesOptions`、`OutboxConfig` / `InboxConfig` | 事件盒抽象与配置在 `Volo.Abp.EventBus`，EF Core 只提供 `IDbContextEventOutbox<TDbContext>` 等实现 | 新增 `SqlSugarDbContextEventOutbox<T>` / `...Inbox<T>` + `OutboxConfig.UseSqlSugar<TDbContext>()`，表结构与 EF 版一致 |
| `AbpDistributedEntityEventOptions.IgnoredEventSelectors` | EF 模块把 `OutgoingEventRecord` / `IncomingEventRecord` 加入忽略列表，防止 Outbox 表写入再触发实体事件 | `AbpSqlSugarModule` 中做同样配置（若复用同名实体） |

## 2. 职责边界

- **适配层负责**：事件收集时机（哪个写操作、调用几次）、聚合根事件转移、Outbox/Inbox 的 SqlSugar 持久化、Outbox 实体的实体事件屏蔽。
- **ABP 负责**：事件去重、排序、发布、重试、分布式总线集成、幂等收件箱处理流程、UOW 提交/回滚。
- **明确不做**：导航属性变更事件、仅外键变更的跳过逻辑、SaveChanges 阶段的统一事件快照（因为无 ChangeTracker）、事件溯源。

## 3. SqlSugar 集成点

| 集成点 | 用法 |
|---|---|
| 写操作完成后的事件挂钩 | 无需 SqlSugar 特性，直接在仓储方法中调用（主路径，强保证） |
| `Aop.DataExecuted`（可选兜底） | 覆盖绕过仓储的原生 `Insertable/Updateable`；`DataAfterModel.EntityValue` 为实体对象，可转交 `IEntityChangeEventHelper`。**注意**：它不含「删除前实体」以外的上下文，且对 `Where(predicate)` 的批量语句不触发实体级事件 |
| `Aop.OnDiffLogEvent` | 仅用于审计（见 05 篇），**不要**用它发领域事件：SQL 级差异无法表达聚合根事件，且会丢失 `IGeneratesDomainEvents` 中的业务事件对象 |
| Outbox/Inbox 表读写 | `client.Insertable(record)`、`Queryable<Record>().Where(...).OrderBy(x => x.CreationTime).Take(max).ToListAsync()`、`Updateable<Record>().SetColumns(...).Where(...)`、`Deleteable<Record>().Where(...)`，与 EF 版 `DbContextEventOutbox/Inbox` 一一对应 |

## 4. 关键实现

### 4.1 实体变更事件 + 聚合根领域事件的统一收集器

```csharp
public class SqlSugarDomainEventCollector : ITransientDependency
{
    protected IUnitOfWorkManager UnitOfWorkManager { get; }
    protected IEntityChangeEventHelper EntityChangeEventHelper { get; }

    public virtual void OnCreated(object entity)
    {
        EntityChangeEventHelper.PublishEntityCreatedEvent(entity);   // 本地 + 可选分布式 ETO
        CollectAggregateEvents(entity);
    }

    public virtual void OnUpdated(object entity)
    {
        // 与 EF Core 对齐：被标记为已删除的实体走 Deleted 事件
        if (entity is ISoftDelete sd && sd.IsDeleted) EntityChangeEventHelper.PublishEntityDeletedEvent(entity);
        else EntityChangeEventHelper.PublishEntityUpdatedEvent(entity);
        CollectAggregateEvents(entity);
    }

    public virtual void OnDeleted(object entity)
    {
        EntityChangeEventHelper.PublishEntityDeletedEvent(entity);
        CollectAggregateEvents(entity);
    }

    protected virtual void CollectAggregateEvents(object entity)
    {
        if (entity is not IGeneratesDomainEvents source) return;
        var uow = UnitOfWorkManager.Current;                 // 仓储入口已保证存在（见 01 篇）

        foreach (var record in source.GetLocalEvents()?.ToArray() ?? Array.Empty<UnitOfWorkEventRecord>())
        {
            uow?.AddOrReplaceLocalEvent(
                new UnitOfWorkEventRecord(record.EventData.GetType(), record.EventData, record.EventOrder));
        }
        source.ClearLocalEvents();                            // 必须清空，防止同一聚合多次写时重复发布

        foreach (var record in source.GetDistributedEvents()?.ToArray() ?? Array.Empty<UnitOfWorkEventRecord>())
        {
            uow?.AddOrReplaceDistributedEvent(
                new UnitOfWorkEventRecord(record.EventData.GetType(), record.EventData, record.EventOrder));
        }
        source.ClearDistributedEvents();
    }
}
```

> 事件记录的具体类型（`record.EventData` / `EventOrder` 的访问方式）以当前 `Volo.Abp.Ddd.Domain` 中 `IGeneratesDomainEvents` 的返回类型为准；EF Core 的 `CreateEventReport`（`AbpDbContext.cs:565-608`）是同一逻辑的参照实现，保持字段逐一对应即可。

### 4.2 与 EF Core 的时序对照

```text
EF Core：  跟踪期收集实体事件 → SaveChanges：CreateEventReport → base.SaveChanges（写库）
           → 事件入 UOW 队列 → CompleteAsync：发布事件（处理器可再写库）→ 再 SaveChanges → Commit

SqlSugar： 写方法：审计赋值 → 立即执行 SQL（已在 UOW 事务内）
           → 实体事件 + 聚合根事件入 UOW 队列
           → CompleteAsync：SaveChanges(no-op) → 发布事件（处理器写库立即 SQL，仍同事务）
           → 再 SaveChanges(no-op) → Commit
```

**不变量**：事件发布发生在 `CommitTransactionsAsync()` 之前；事件处理器抛异常 ⇒ UOW 回滚 ⇒ 包括原始业务 SQL、Outbox 记录、处理器内 SQL 在内的全部写入回滚。

**差异与注意事项**：
- 事件处理器拿到的实体**已经落库**（自增 Id、数据库默认值已生效，可用 `Aop.DataExecuted` 回填）；EF Core 同样在 SaveChanges 之后，语义一致。
- 「实体被多次 Update」时：EF Core 只在 SaveChanges 收集一次聚合根事件；SqlSugar 每次 `UpdateAsync` 都收集，因此**必须在收集后立即 `Clear...()`**，否则同一聚合根上的事件会重复入队。实体变更事件（Created/Updated/Deleted）由 ABP 按实体去重，无需适配层处理。
- `InsertManyAsync/UpdateManyAsync/DeleteManyAsync` 需逐实体调用收集器；ABP 会对同一实体的重复实体事件去重，但聚合根业务事件是否重复由领域代码负责（推荐在聚合方法内只记录一次）。

### 4.3 Outbox / Inbox 的 SqlSugar 实现

ABP 的 `IDbContextEventOutbox<TDbContext>` / `IDbContextEventInbox<TDbContext>` 定义在 `Volo.Abp.EntityFrameworkCore` 包中，**不能直接引用**（会把 EF Core 依赖带进来）。适配层定义自己的接口，但实现 `Volo.Abp.EventBus` 的 `IEventOutbox` / `IEventInbox`：

```csharp
public interface IHasSqlSugarEventOutbox
{
    ISugarQueryable<OutgoingEventRecord> OutgoingEvents { get; }  // 经 IAbpSqlSugarDbContext.Client.Queryable<>()
}

public class SqlSugarDbContextEventOutbox<TDbContext> : IEventOutbox
    where TDbContext : IAbpSqlSugarDbContext, IHasSqlSugarEventOutbox
{
    [UnitOfWork]
    public virtual async Task EnqueueAsync(OutgoingEventInfo outgoingEvent)
    {
        var db = await DbContextProvider.GetDbContextAsync();
        await db.Client.Insertable(new OutgoingEventRecord(outgoingEvent)).ExecuteCommandAsync();
        // 与业务写入同一 UOW、同一事务；不调用任何 SaveChanges
    }

    [UnitOfWork]
    public virtual async Task<List<OutgoingEventInfo>> GetWaitingEventsAsync(
        int maxCount, Expression<Func<IOutgoingEventInfo, bool>>? filter = null, CancellationToken ct = default)
    {
        var db = await DbContextProvider.GetDbContextAsync();
        // filter 复用 ABP 的 InboxOutboxFilterExpressionTransformer 思路转换为 OutgoingEventRecord 表达式
        var list = await db.OutgoingEvents
            .OrderBy(x => x.CreationTime)
            .Take(maxCount)
            .ToListAsync(ct);
        return list.Select(x => x.ToOutgoingEventInfo()).ToList();
    }

    [UnitOfWork]
    public virtual async Task DeleteAsync(Guid id)
    {
        var db = await DbContextProvider.GetDbContextAsync();
        await db.Client.Deleteable<OutgoingEventRecord>().Where(x => x.Id == id).ExecuteCommandAsync();
    }
    // DeleteManyAsync 同理：ids.Contains(x.Id)，注意分批（见 02 篇 §7）
}
```

配置扩展与实体映射：

```csharp
public static class SqlSugarOutboxConfigExtensions
{
    public static void UseSqlSugar<TDbContext>(this OutboxConfig outboxConfig)
        where TDbContext : IAbpSqlSugarDbContext, IHasSqlSugarEventOutbox
    {
        outboxConfig.ImplementationType = typeof(SqlSugarDbContextEventOutbox<TDbContext>);
        outboxConfig.DatabaseName = ConnectionStringNameAttribute.GetConnStringName<TDbContext>();
    }
}

// 模块中：阻止 Outbox/Inbox 记录自身再触发实体变更事件（对齐 AbpEntityFrameworkCoreModule）
Configure<AbpDistributedEntityEventOptions>(options =>
{
    options.IgnoredEventSelectors.Add<OutgoingEventRecord>();
    options.IgnoredEventSelectors.Add<IncomingEventRecord>();
});
```

**表结构兼容性**：`OutgoingEventRecord` / `IncomingEventRecord` 按 EF 版同名字段实现（Outbox：`Id`、`EventName`（必填、`MaxEventNameLength`）、`EventData`（必填）、`CreationTime` 并建索引；Inbox：`MessageId`、`Status`（Pending/Processed/Discarded）、`RetryCount`、`NextRetryTime`、`HandledTime`、`CreationTime` 等，完整字段与长度以 EF 版实体为准）。表名沿用 `AbpCommonDbProperties.DbTablePrefix + "EventOutbox" / "EventInbox"` 与 `DbSchema`，保证同一数据库中 EF 与 SqlSugar 实现可互换/共存。

**Inbox 状态更新**：`MarkAsProcessedAsync` / `RetryLaterAsync` / `MarkAsDiscardAsync` / `DeleteOldEventsAsync` 用 `Updateable<IncomingEventRecord>().SetColumns(...).Where(...)`（对应 EF 的 `ExecuteUpdateAsync`/`ExecuteDeleteAsync`），时间一律 `IClock.Now`；`ExistsByMessageIdAsync(messageId)` 用于消费幂等。

## 5. 事务与生命周期

| 阶段 | 行为 |
|---|---|
| 业务写方法内 | SQL 立即执行；事件仅入 UOW 队列，**不**立即调用 `ILocalEventBus.PublishAsync` |
| `CompleteAsync` 事件循环 | 本地事件同步发布；分布式事件按总线实现直接发送或写 Outbox（Outbox 写入与业务同事务） |
| 事件处理器内写库 | 使用同一 UOW client（01 篇 key 规则），同一事务；处理器再触发的事件进入下一轮循环 |
| 提交 | 全部事件处理完毕后提交事务；Outbox 记录随业务一起落库，由后台轮询转发 |
| 回滚/异常 | 队列中未发布事件被丢弃；已执行的 SQL 与 Outbox 记录一并回滚 |
| UOW 之外 | 仓储入口已禁止；若直接用 `IEntityChangeEventHelper`，默认实现只记录警告并丢弃事件（与 EF 相同） |

## 6. 不支持/降级的 ABP 事件能力（必须在团队文档中明示）

| EF Core 能力 | SqlSugar 适配状态 |
|---|---|
| 导航属性变更触发 `EntityUpdatedEvent`（`PublishEntityUpdatedEventWhenNavigationChanges`） | 不支持：无 ChangeTracker 与 `AbpEfCoreNavigationHelper` 等价物；导航变更请显式 `UpdateAsync` 聚合根 |
| 仅外键变更跳过事件（`IsOnlyForeignKeysModified`） | 不支持：SqlSugar 全字段更新，每次 `UpdateAsync` 都会发 Updated |
| 导航变更联动更新聚合根并发戳/版本（`UpdateAggregateRootWhenNavigationChanges`） | 不支持：需应用层显式调用聚合根 `UpdateAsync` |
| `DisableAuditingAttribute.PublishEntityEvent` 属性级控制 | 不支持：只能实体级控制 |
| `SaveChangesOnDbContextAsync`（跳过 ABP 概念的保存） | 对应概念是「绕过仓储直接 `client.Insertable/Updateable`」，同样无事件；文档中作为逃逸通道标注 |

## 7. 异常与边界处理

| 场景 | 处理 |
|---|---|
| 同一聚合根多次 `UpdateAsync` | 收集后立即 `ClearLocalEvents/ClearDistributedEvents`，否则事件重复；写入单元测试覆盖 |
| 事件处理器抛异常 | 由 UOW 回滚，**不要**在收集器中 try/catch 吞掉 |
| 无 UOW 调用事件辅助接口 | 仅警告日志（ABP 默认行为）；适配层在仓储层已从根源禁止 |
| Outbox 表写入触发自身实体事件 | `IgnoredEventSelectors` 必须配置，否则产生噪音事件甚至递归 |
| 分布式事件开启但无 Outbox | 与 ABP 相同：`CompleteAsync` 中直接调用总线，发送失败导致 UOW 失败回滚（业务已回滚但总线可能已发出部分消息——ABP 原有限制，建议启用 Outbox） |
| 事件顺序 | 使用 `EventOrderGenerator.GetNext()` 与 `UnitOfWorkEventRecord.EventOrder`，不自行编号 |
| 大批量写入的事件量 | 每实体一条实体事件，注意 UOW 队列规模；批量导入场景考虑显式跳过事件（走原生写并记录原因） |
| 跨库（不同连接串） | 事件队列属于 UOW，跨库写入仍在各自本地事务；分布式一致性依赖 Outbox，而非事件本身 |

## 8. 兼容性与验证要点

- [ ] `InsertAsync` → 恰好 1 条 `EntityCreatedEventData<T>`；`UpdateAsync` → 1 条 Updated（或实体已删除时 Deleted）；`DeleteAsync` → 1 条 Deleted；同一 UOW 多次更新同一实体只保留 1 条（ABP 去重）。
- [ ] 聚合根 `AddLocalEvent` 后调用仓储写方法：事件在 `CompleteAsync` 中发布且**只发布一次**；多次 Update 不重复。
- [ ] 事件处理器中再写库：与业务写入同事务；处理器抛异常时业务表与处理器写入均回滚。
- [ ] 配置 `AutoEventSelectors` 后：分布式 `EntityCreatedEto<>` 等经 `IEntityToEtoMapper` 映射并入队；`IgnoredEventSelectors` 命中的实体不发布。
- [ ] Outbox：业务提交后 Outbox 表存在记录且同事务；业务回滚时无 Outbox 记录；`GetWaitingEventsAsync` 按 `CreationTime` 排序、限量正确；`DeleteAsync/DeleteManyAsync` 物理删除。
- [ ] Inbox：`ExistsByMessageIdAsync` 幂等；`MarkAsProcessed/RetryLater/MarkAsDiscard` 字段与 `IClock` 时间正确；`DeleteOldEventsAsync` 只清理 Processed/Discarded 且早于保留期的记录。
- [ ] Outbox/Inbox 实体写入不产生额外实体事件（验证 `IgnoredEventSelectors` 生效）。
- [ ] 表结构与 EF 版一致：同库下 EF Outbox 与 SqlSugar Outbox 可交替读取对方写入的记录（互换性测试，若项目计划混用）。
- [ ] 无 UOW 场景：仅警告日志，不抛未处理异常、不产生部分发布。
