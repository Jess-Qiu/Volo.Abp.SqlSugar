# Volo.Abp.SqlSugar.Example.Full

ASP.NET Core Web API + Swagger 的 SqlSugar 适配层完整示例，复用 `Volo.Abp.SqlSugar.Example.Shared`，演示 CRUD、多租户、软删除、本地领域事件、乐观并发、工作单元回滚以及分布式事件 Outbox/Inbox 存储。

## 运行

在仓库根目录执行：

```bash
dotnet run --project example/Volo.Abp.SqlSugar.Example.Full/Volo.Abp.SqlSugar.Example.Full.csproj
```

- 地址：`http://localhost:5102`
- Swagger：`http://localhost:5102/swagger`（根路径自动跳转）
- 数据库：输出目录下的 `warehouse-full.db`，启动时用 SqlSugar CodeFirst 幂等创建 `Warehouses`、`StockItems`、`AbpEventOutbox`、`AbpEventInbox` 四张表。
- 数据会跨重启保留。需要空白演示环境时，先停止进程，再删除上述数据库文件。

以下 curl 示例均以 `BASE=http://localhost:5102` 为前缀。请求体使用英文避免终端编码差异；中文请使用 UTF-8，查询参数中的中文需要 URL 编码。

## 1. CRUD 与自动提交

```bash
BASE=http://localhost:5102
curl -s -X POST "$BASE/api/warehouses" \
  -H 'Content-Type: application/json' \
  -d '{"code":"WH-HOST","name":"Host Warehouse","sku":"SKU-001","quantity":100}'
# 从响应保存 id（也可直接用 jq）：
HOST_ID=<返回的-id>
curl -s "$BASE/api/warehouses/$HOST_ID"
curl -s "$BASE/api/warehouses?keyword=Host&skip=0&take=20"
curl -s "$BASE/api/warehouses/count"
curl -s -X PUT "$BASE/api/warehouses/$HOST_ID/rename" \
  -H 'Content-Type: application/json' -d '{"newName":"Host Warehouse Renamed"}'
```

创建仓库与库存位于同一工作单元；服务方法没有显式 `CompleteAsync`，请求成功后由 ABP 自动提交。

## 2. 多租户请求头

自定义 `TenantHeaderMiddleware` 从 `X-Tenant-Id` 读取 GUID，以 `ICurrentTenant.Change` 包装后续管道。无请求头表示宿主；非法 GUID 返回 400。

```bash
A=11111111-1111-1111-1111-111111111111
B=22222222-2222-2222-2222-222222222222

curl -s -X POST "$BASE/api/warehouses" \
  -H 'Content-Type: application/json' \
  -d '{"code":"WH-HOST-MT","name":"Host Tenant Warehouse","sku":"SKU-H","quantity":1}'
curl -s -X POST "$BASE/api/warehouses" \
  -H "X-Tenant-Id: $A" -H 'Content-Type: application/json' \
  -d '{"code":"WH-A","name":"Tenant A Warehouse","sku":"SKU-A","quantity":2}'

curl -s "$BASE/api/tenants/current"                 # tenantId=null，仅统计宿主数据
curl -s -H "X-Tenant-Id: $A" "$BASE/api/tenants/current" # 仅统计 A
curl -s -H "X-Tenant-Id: $B" "$BASE/api/tenants/current" # B 的 warehouseCount=0
```

在全新数据库中，上述三次查询的仓库数依次为 1、1、0。若已执行过 CRUD 或其他演示，应比较各请求的增量，或先重置数据库。

## 3. 软删除与回收站

```bash
curl -s -X DELETE "$BASE/api/warehouses/$HOST_ID"
curl -s -i "$BASE/api/warehouses/$HOST_ID"          # 404，默认软删除过滤生效
curl -s "$BASE/api/warehouses/recycle-bin"          # 对应记录 IsDeleted=true，且有删除审计字段
```

回收站接口在共享服务内临时 `Disable<ISoftDelete>`，只查询已删除记录。

## 4. 本地领域事件与实体删除事件

模块启动时显式订阅 `WarehouseCreatedEvent`、`WarehouseRenamedEvent` 和 `EntityDeletedEventData<Warehouse>`，写入进程内单例 `WarehouseEventLog`。

```bash
curl -s "$BASE/api/events"
```

对同一仓库依次创建、更名、删除后，日志包含三种对应条目。日志只保存在当前进程内存中，重启即清空。

## 5. 乐观并发

```bash
curl -s -X POST "$BASE/api/warehouses" \
  -H 'Content-Type: application/json' \
  -d '{"code":"WH-CONC","name":"Concurrency Warehouse","sku":"SKU-C","quantity":1}'
CONC_ID=<返回的-id>
curl -s -X POST "$BASE/api/warehouses/$CONC_ID/concurrency-demo"
# 响应文本包含 AbpDbConcurrencyException
```

该演示读取两个快照，第一个更新成功，第二个使用过期并发戳更新并被拒绝。

## 6. 回滚

异常冒泡方式返回 HTTP 500；不要在 Controller 中吞掉业务异常：

```bash
BEFORE=$(curl -s "$BASE/api/warehouses/count")
curl -s -o /dev/null -w '%{http_code}\n' \
  -X POST "$BASE/api/warehouses/rollback-demo" \
  -H 'Content-Type: application/json' -d '"WH-ROLLBACK"' # 500
AFTER=$(curl -s "$BASE/api/warehouses/count")
printf 'before=%s after=%s\n' "$BEFORE" "$AFTER"   # 两者相等
```

显式回滚方式由共享服务在捕获异常后调用 `IUnitOfWork.RollbackAsync`：

```bash
curl -s -X POST "$BASE/api/warehouses/rollback-demo-explicit" \
  -H 'Content-Type: application/json' -d '"WH-ROLLBACK-EXPLICIT"'
# {"before":N,"after":N,"rolledBack":true}
```

## 7. Outbox

```bash
OUTBOX_JSON=$(curl -s -X POST "$BASE/api/eventbox/outbox" \
  -H 'Content-Type: application/json' \
  -d '{"eventName":"demo.outgoing","eventData":"hello-outbox"}')
printf '%s\n' "$OUTBOX_JSON"
OUTBOX_ID=$(printf '%s' "$OUTBOX_JSON" | jq -r .id)

curl -s "$BASE/api/eventbox/outbox?maxCount=10"      # 包含刚入盒的 id
curl -s -i -X DELETE "$BASE/api/eventbox/outbox/$OUTBOX_ID" # 204
curl -s "$BASE/api/eventbox/outbox?maxCount=10"      # 不再包含该 id
```

`eventData` 在 API 中是 UTF-8 文本；存储及 `OutgoingEventInfo` 响应中是 `byte[]`，JSON 通常显示为 Base64。

## 8. Inbox 幂等查询与处理状态

```bash
INBOX_JSON=$(curl -s -X POST "$BASE/api/eventbox/inbox" \
  -H 'Content-Type: application/json' \
  -d '{"messageId":"message-demo-001","eventName":"demo.incoming","eventData":"hello-inbox"}')
printf '%s\n' "$INBOX_JSON"
INBOX_ID=$(printf '%s' "$INBOX_JSON" | jq -r .id)

curl -s "$BASE/api/eventbox/inbox/exists/message-demo-001" # true
curl -s "$BASE/api/eventbox/inbox/exists/missing"           # false
curl -s -X POST "$BASE/api/eventbox/inbox/$INBOX_ID/process"
# {"id":"...","status":"Processed","stillWaiting":false}
curl -s "$BASE/api/eventbox/inbox/exists/message-demo-001" # 仍为 true：存在性不等于待处理
```

Outbox/Inbox 均通过 ABP 标准 `OutboxConfig.UseSqlSugar<WarehouseDbContext>()` / `InboxConfig.UseSqlSugar<WarehouseDbContext>()` 配置。本示例关闭后台发送与处理，避免后台任务抢先消费，完全通过 API 手动演示。接口直接注入适配层具体事件盒类型；其 `[UnitOfWork]` 方法由 Autofac/ABP 拦截，非 GET 请求使用 ABP 的事务工作单元。

## 与 Basic 的差异

- 监听端口由 5101 改为 5102，数据库独立。
- 复用 Basic 的 Web 宿主、Autofac、Swagger、CRUD 与两种回滚方式。
- 新增请求头多租户、回收站、领域事件日志、并发冲突端点。
- 配置并建表 Outbox/Inbox，提供手动入盒、等待列表、物理删除、MessageId 存在性查询及处理状态迁移 API。

## 已知边界

- 这是单进程演示：租户头未经认证，不能作为生产环境租户安全边界；事件日志不持久化。
- Sqlite 文件锁与部署环境会影响并发/多实例行为；本示例只验证单实例。
- Outbox/Inbox API 展示存储原语，不模拟消息代理、网络投递或端到端分布式事件处理。
- `MessageId` 存在性接口用于演示幂等判断，但示例本身没有添加唯一约束，也没有实现消费者去重策略。
- 事件盒后台发送/处理被刻意关闭；生产使用时应按实际消息总线与轮询策略开启。

## 本次实测记录

项目 `dotnet build` 成功，Swagger 返回 200。使用本文 curl 命令在 5102 端口实测得到：

- 多租户：宿主与租户 A 各创建一条后，依次返回 `{"tenantId":null,"warehouseCount":1}`、`tenantId=A, warehouseCount=1`、`tenantId=B, warehouseCount=0`；非法租户头返回 400。
- 软删除：更名成功，DELETE 返回 204，默认 GET 返回 404，回收站记录包含 `"isDeleted":true` 与 `deletionTime`。
- 事件：`GET /api/events` 同时出现 `WarehouseCreatedEvent`、`WarehouseRenamedEvent`、`EntityDeletedEventData<Warehouse>`。
- 并发：响应为 `已按预期抛出 AbpDbConcurrencyException：过期并发戳的更新被拒绝。`
- Outbox：入盒后等待列表包含对应 id，DELETE 返回 204，再次查询为 `[]`。
- Inbox：已入盒 MessageId 查询为 `true`，缺失值为 `false`；处理返回 `{"status":"Processed","stillWaiting":false}`。直接读取 Sqlite 可看到该记录 `Status=2` 且 `HandledTime` 非空。
- 回滚：异常冒泡请求返回 500，前后 `warehouseCount` 均为 1；显式回滚返回 `{"before":1,"after":1,"rolledBack":true}`。

实测中发现共享服务在显式回滚后继续用旧 SqlSugar 上下文计数会出现“事务对象与连接不匹配”。已在 Shared 中改为回滚后开启独立、非事务的 `requiresNew` 工作单元查询实际行数，方法签名与 HTTP 契约保持不变。
