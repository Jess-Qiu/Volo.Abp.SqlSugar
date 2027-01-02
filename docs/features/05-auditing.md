# 05 审计（Auditing）与乐观并发适配

> 本篇结论：审计属性（创建/修改/删除人及时间、实体版本）、GUID 主键、并发戳，全部在**仓储写方法内显式调用 ABP 现有服务**完成，与 EF Core 使用同一组 `IAuditPropertySetter` / `IGuidGenerator` / `IClock`，因此上层无感知。实体变更历史（EntityHistory）是 EF Core 依赖 ChangeTracker 的能力，SqlSugar 侧用 `Aop.OnDiffLogEvent` 做**可选的降级实现**，覆盖面和语义都不同，默认建议关闭。乐观并发必须自己实现「`WHERE 主键 + 原并发戳` + 影响行数检查」，这是与 EF Core 差异最大、也最容易被忽略的一点。

## 1. 与 ABP DDD 抽象的接口映射

| ABP 抽象 | 作用 | SqlSugar 适配方式 |
|---|---|---|
| `IAuditPropertySetter` | `SetCreationProperties` / `SetModificationProperties` / `SetDeletionProperties` / `IncrementEntityVersionProperty` | 直接注入并在仓储写方法中调用（同 `AbpDbContext` 的用法） |
| `IClock` | 统一时钟（UTC/本地） | 所有时间赋值都经由 `IAuditPropertySetter`（内部用 `IClock`），禁止 `DateTime.Now` |
| `IGuidGenerator` / `SimpleGuidGenerator.Instance` | 主键生成 | `CheckAndSetId`：`IEntity<Guid>` 且 `Id == default` 时 `EntityHelper.TrySetId(...)` |
| `IHasConcurrencyStamp` | 乐观并发令牌 | 读取快照 + 更新时旋转 + WHERE 条件 + `AbpDbConcurrencyException` |
| `IEntity<Guid>` 的 `DatabaseGeneratedAttribute` | 数据库生成主键时跳过 Guid 赋值 | 与 EF Core `TrySetGuidId` 一致；同时尊重 SqlSugar `[SugarColumn(IsIdentity = true)]` |
| `IAuditingManager` / `IAuditingStore` / `AuditLogInfo.EntityChanges` | 请求级审计日志与实体变更收集 | 请求级审计由 ABP Web 层完成（与 ORM 无关）；实体变更由可选 DiffLog 实现补充 |
| `AbpAuditingOptions` / `AuditingHelper.IsEntityHistoryEnabled(entityType)` / `EntityHistorySelectors` | 哪些实体记录变更历史 | DiffLog 回调中先检查该开关，未启用直接返回 |
| `DisableAuditingAttribute` | 属性级禁用审计更新/事件 | 仓储内不感知（无 ChangeTracker 属性级变更检测），见 §6 的明确降级说明 |
| `AbpDbConcurrencyException`（`src/Volo.Abp.Data`） | 并发冲突异常 | UPDATE/软删除影响行数 0 时抛出 |

EF Core 参照（`src/Volo.Abp.EntityFrameworkCore/.../AbpDbContext.cs`）：
- `ApplyAbpConceptsForAddedEntity` = `CheckAndSetId` + `SetConcurrencyStampIfNull` + `SetCreationAuditProperties`；
- `ApplyAbpConceptsForModifiedEntity` = `IncrementEntityVersionProperty` + `SetModificationAuditProperties`（若 `IsDeleted` 再 `SetDeletionAuditProperties`）；
- `UpdateConcurrencyStamp`：`OriginalValue = 当前 stamp`，然后 `stamp = Guid.NewGuid().ToString("N")`；
- `EntityHistoryHelper`（600 行）依赖 `ChangeTracker.Entries()`，**不可移植**。

## 2. 职责边界

- **适配层负责**：写操作前的属性赋值、主键生成、并发戳校验与异常、可选的实体变更差异收集。
- **ABP 已有能力直接复用**：请求级审计日志（`IAuditingManager`）、审计属性赋值规则（`IAuditPropertySetter` 实现里处理 `ICurrentUser`、`IClock`、`IMultiTenant`）、审计存储（`IAuditingStore`）、分布式审计事件。
- **明确不做**：导航属性变更审计、属性级「哪些列被修改」的精确追踪（无 ChangeTracker）、`DisableAuditingAttribute` 的属性级语义（只能按实体级处理）。

## 3. SqlSugar 集成点（源码依据）

| 机制 | API / 类型 | 用途与限制 |
|---|---|---|
| 写入前逐列拦截 | `Aop.DataExecuting : Action<object, DataFilterModel>`；`DataFilterModel { OperationType: InsertByObject/UpdateByObject/DeleteByObject, EntityColumnInfo, EntityValue, PropertyName, SetValue(value) }`（`Enum/DataFilterType.cs`） | 兜底审计赋值，覆盖绕过仓储的 `Insertable/Updateable` 调用；**按列触发**，不是按实体；`DeleteByObject` 只在按实体删除时触发 |
| 写入后回调 | `Aop.DataExecuted : Action<object, DataAfterModel>`（`EntityColumnInfos/EntityValue/Entity/GetValue/SetValue`） | 读取数据库生成值（自增 Id 等） |
| 变更差异 | `Insertable/Updateable/Deleteable.Saveable.EnableDiffLogEvent(object businessData = null)` + `Aop.OnDiffLogEvent : Action<DiffLogModel>` | `DiffLogModel { BeforeData, AfterData, Sql, Parameters, Time, BusinessData, DiffType }`（`Entities/DiffLogModel.cs`）；**必须逐条 Enable 才有差异数据** |
| SQL 日志/异常 | `Aop.OnLogExecuting` / `OnLogExecuted` / `OnError` / `OnGetDataReadered` | SQL 日志、耗时、失败诊断；回调注册在 `CurrentConnectionConfig.AopEvents` 上，属**连接配置级共享** |
| SQL 改写（不推荐用于审计） | `Aop.OnExecutingChangeSql` | 仅用于特殊诊断，不用于审计赋值 |
| 实体映射服务 | `ConfigureExternalServices.EntityService : Action<PropertyInfo, EntityColumnInfo>` / `EntityNameService : Action<Type, EntityInfo>`（`Entities/ConnectionConfig.cs:102+`） | 列名/表名/主键/自增/并发戳列映射；**只能改映射，不能改运行时值** |
| 列差异与并发列 | `EntityMaintenance`（`Abstract/EntityMaintenance`）、`[SugarColumn(IsPrimaryKey, IsIdentity, IsNullable, Length, ColumnDescription)]` | 并发戳建议 `varchar(40)`（对齐 ABP `ConcurrencyStampConsts.MaxLength`） |

## 4. 审计属性与主键：主路径实现

```csharp
// Insert（顺序与 EF Core 的 ApplyAbpConceptsForAddedEntity 一致）
CheckAndSetId(entity);                          // IEntity<Guid> & 无 DatabaseGenerated & 非 IsIdentity
SetConcurrencyStampIfNull(entity);              // IHasConcurrencyStamp 且为 null → Guid("N")
AuditPropertySetter.SetCreationProperties(entity);

// Update（顺序与 ApplyAbpConceptsForModifiedEntity 一致）
AuditPropertySetter.IncrementEntityVersionProperty(entity);   // IHasEntityVersion
AuditPropertySetter.SetModificationProperties(entity);
if (entity is ISoftDelete sd && sd.IsDeleted)
{
    AuditPropertySetter.SetDeletionProperties(entity);
}
RotateConcurrencyStamp(entity);                 // 生成新 stamp，旧 stamp 进入 WHERE

// Delete（软删除）：见 03 篇，SetDeletionProperties 后走同一 UPDATE 通道
```

兜底（可选）：`Aop.DataExecuting` 中对 `OperationType == InsertByObject` 且 `PropertyName == nameof(IHasCreationTime.CreationTime)` 且当前值为默认值时 `model.SetValue(clock.Now)`。该兜底只用于「绕过仓储的原生写入」，**主路径仍以仓储为准**，避免两处赋值规则漂移。

## 5. 乐观并发的完整实现（重点）

### 5.1 原并发戳从哪来

EF Core 通过 `OriginalValue` 自动保留读取时的 stamp；SqlSugar 无此概念，需要适配层自己维护：

| 场景 | 策略 |
|---|---|
| 同一 UOW 内「Get → 修改 → Update」（ABP 应用服务标准写法） | 适配层在**读取出口**（`GetAsync` / `FindAsync` / `GetListAsync` / `GetPagedListAsync` / `First...` 等）对 `IHasConcurrencyStamp` 实体做快照：`UOW.Items` 中保存 `ConditionalWeakTable<IEntity, string>`（或弱引用字典），Update 时取快照作为 `originalStamp` |
| 跨请求并发编辑（DTO 携带 `ConcurrencyStamp`） | 以实体上的 stamp 作为 `originalStamp`（ABP 应用服务通常把 DTO 的 stamp 映射回实体）；快照不存在时退回该值 |
| 快照与实体当前值都没有 | 按实体当前值执行，并在日志中提示「未启用并发快照，仅提供弱并发保护」；不要跳过 WHERE 条件 |

### 5.2 更新语句

```csharp
protected virtual async Task<int> ConcurrencyAwareUpdate(SqlSugarClient client, TEntity entity)
{
    if (entity is not IHasConcurrencyStamp stamped)
    {
        return await client.Updateable(entity).ExecuteCommandAsync();
    }

    var original = ConcurrencyStampSnapshot.TakeOrCurrent(entity, stamped.ConcurrencyStamp);
    var newStamp = Guid.NewGuid().ToString("N");

    // 注意：先构造 UPDATE（SET 中使用新 stamp），再追加 WHERE（主键 + 原 stamp）。
    // 必须验证最终 SQL 同时包含两个条件：
    //   Updateable(entity) 默认按主键更新，额外 Where 可能「追加」也可能「覆盖」默认主键条件，
    //   以 Aop.OnLogExecuting 捕获的 SQL 为准；若覆盖，则改为显式主键 + 并发戳的 Where 表达式。
    stamped.ConcurrencyStamp = newStamp;
    return await client.Updateable(entity)
        .Where(BuildKeyAndStampExpression(entity, original))
        .ExecuteCommandAsync();
}
```

- `BuildKeyAndStampExpression`：`it => it.Id == key && it.ConcurrencyStamp == original`（泛型主键表达式需实测，见 02 篇 §7）。
- **影响行数为 0 ⇒ 抛 `AbpDbConcurrencyException`**：可能他人已修改/删除；交给 ABP 全局异常处理（HTTP 409 语义由应用层决定）。
- 软删除、`UpdateManyAsync` 全部走同一通道；批量场景逐实体保留独立原戳。
- 并发冲突后**不要**在适配层自动重试（与 EF Core 一致，由应用层决定重读合并策略）。

## 6. 实体变更历史（可选，降级实现）

### 6.1 方案

```text
仓储写方法：Insertable/Updateable/Deleteable.EnableDiffLogEvent(businessData: entityTypeFullName)
        ↓（SqlSugar 执行 SQL 后触发）
Aop.OnDiffLogEvent(diffLog)
        ↓ 先判断 AuditingManager.Current?.Log != null && AuditingHelper.IsEntityHistoryEnabled(entityType)
        ↓ 使用 EntityMaintenance 把「列名」反射回「属性名」
EntityChangeInfo { EntityId, EntityTypeFullName, ChangeType, PropertyChanges[] }
        ↓
AuditingManager.Current.Log.EntityChanges.Add(...)
```

### 6.2 与 EF Core 实体历史的差异（必须写入文档与验收标准）

| 维度 | EF Core `EntityHistoryHelper` | SqlSugar DiffLog 方案 |
|---|---|---|
| 变更来源 | ChangeTracker 快照（属性级原值/新值） | SQL 级 Before/After 表列数据，只有 `EnableDiffLogEvent` 的语句有数据 |
| 导航属性变更 | 支持（`AbpEfCoreNavigationHelper`） | 不支持 |
| 属性名 | 直接来自实体元数据 | 需要列名 → 属性名反解，映射缺失时只能记录列名 |
| 软删除 | 记录为 Modified（IsDeleted 变化） | 同左（因为就是 UPDATE），一致 |
| 批量语句 | 每实体一条变更 | 取决于 SqlSugar 批量实现，可能合并，需实测 |
| 性能 | 保存前后内存比较 | 需要 SqlSugar 额外查询 BeforeData（成本随语句增加），默认关闭 |
| `DisableAuditingAttribute` 属性级控制 | 支持 | 不支持，只能按 `AbpAuditingOptions.EntityHistorySelectors` 做实体级过滤 |

### 6.3 AOP 注册的线程安全

`AopProvider` 的所有 setter 都写入 `Context.CurrentConnectionConfig.AopEvents`，即**同一 ConnectionConfig 下所有 client 共享回调**。因此：

- 回调内**禁止**捕获某个具体请求的服务实例；统一从 `IAbpLazyServiceProvider` / 静态 AsyncLocal 上下文（`IAuditingManager.Current`、`ICurrentTenant`、`ICurrentUser`）取当前请求状态。
- 安装回调时用 `+=` 追加而非覆盖（`ConnectionConfig.AopEvents` 是普通委托字段，覆盖会抹掉应用自己的 SQL 日志）。
- 多数据库（多 ConnectionConfig）需要分别为每个配置安装。

> 内置 SQL 日志（`AbpSqlSugarSqlLoggingOptions`）只拦截 SQL 命令级的 `OnLogExecuting`/`OnLogExecuted`/`OnError`，通过 `+=` 追加且默认关闭；它与本节实体级审计、`DataExecuting` 和 `OnDiffLogEvent` 相互独立，可并存而不会互相覆盖。配置方式见 `docs/guide/04-configuration.md` §4.5。

## 7. 事务与生命周期

- 审计赋值发生在 SQL 之前、UOW 事务之内；并发冲突抛异常 → UOW 回滚，本 UOW 其他写入一并回滚。
- DiffLog 回调在 SQL 执行后触发，仍处于同一 UOW；此处**只读内存并追加到 `AuditLog`**，不要再执行写库操作，避免事件/审计递归。
- 请求结束时由 ABP 审计体系（`IAuditingStore`）持久化审计日志，与 UOW 提交无强一致关系（ABP 本身也不保证审计与业务同事务，保持原语义）。

## 8. 异常与边界处理

| 场景 | 处理 |
|---|---|
| 自增主键 + `IEntity<Guid>` 混用 | 启动校验：`[SugarColumn(IsIdentity = true)]` 与 Guid 主键同时出现时抛配置异常 |
| 更新影响行数 0 但非并发原因（如主键错误/被过滤） | 同样抛并发异常并在日志中输出主键、原戳、SQL，便于定位；不尝试「查一下再决定」 |
| `IHasConcurrencyStamp` 为 null | Insert 时自动赋值；Update 时为 null 视为缺少快照，记录警告并退化为仅主键更新（需项目显式选择是否允许） |
| 时间字段 | 一律 `IClock.Now`；禁止 SqlSugar `LogicDeleteProvider` 的 `DateTime.Now` 路径（见 03 篇）；`DateTime` 的 Kind/时区规范化按项目统一规范在 `DataExecuting` 或实体赋值处处理 |
| 审计回调异常 | 不吞掉业务异常；DiffLog 映射失败仅记录警告，不能让历史收集失败影响业务提交（但审计赋值失败必须失败） |
| 绕过仓储的原生写（`client.Insertable` 等） | 只有 AOP 兜底赋值；无并发保护、无精确事件，代码评审中限制使用 |
| `ExecuteUpdate/ExecuteDelete` 类批量 SQL | 无实体级审计与并发能力，等同于 EF 的 `ExecuteDelete` 语义，文档标注为「逃逸通道」 |

## 9. 兼容性与验证要点

- [ ] Insert：`Id`（Guid）、`CreationTime/CreatorId`、`ConcurrencyStamp` 正确；`IsIdentity` 实体不生成 Guid。
- [ ] Update：`LastModificationTime/LastModifierId`、`EntityVersion+1`、新并发戳写入，且 WHERE 含主键 + 原戳（用 `OnLogExecuting` 断言 SQL 与参数）。
- [ ] 两个并行 UOW 修改同一行：先提交者成功，后者抛 `AbpDbConcurrencyException`，数据库保持先提交者的值。
- [ ] 软删除：`DeletionTime/DeleterId` 使用 `IClock`/当前用户；还原操作（`Disable<ISoftDelete>` + Update）能基于新戳成功。
- [ ] 批量更新：每个实体使用各自原戳，任一冲突整体回滚。
- [ ] DiffLog 开启时：`EntityChanges` 写入当前请求 `AuditLog`，实体/属性名正确；关闭时零额外 SQL（验证无 BeforeData 查询）。
- [ ] AOP 回调在并发请求下不串数据（并发 50 请求，校验 `AuditLog` 与请求一一对应）。
- [ ] `IAuditPropertySetter` 自定义实现（如扩展字段）在 SqlSugar 路径同样生效。
