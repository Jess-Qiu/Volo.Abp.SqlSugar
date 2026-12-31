# 06 命令行或接口调用方式

> 所属系列：[使用指南](./README.md) ｜ 上一篇：[05 常见使用流程与示例](./05-tutorials.md) ｜ 下一篇：[07 常见问题与排查](./07-troubleshooting.md)

### 6.1 常用 CLI 命令

| 用途 | 命令（在仓库根目录执行） |
|---|---|
| 还原与构建解决方案 | `dotnet build Volo.Abp.SqlSugar.slnx`（已还原依赖时可用 `dotnet build Volo.Abp.SqlSugar.slnx --no-restore` 跳过还原） |
| 运行全部集成测试 | `dotnet test test/Volo.Abp.SqlSugar.Tests/Volo.Abp.SqlSugar.Tests.csproj` |
| 本地打包主库 NuGet 包 | `dotnet pack src/Volo.Abp.SqlSugar/Volo.Abp.SqlSugar.csproj -c Release` |
| 运行控制台示例 | `dotnet run --project example/Volo.Abp.SqlSugar.Example/Volo.Abp.SqlSugar.Example.csproj` |
| 运行 Basic Web 示例 | `dotnet run --project example/Volo.Abp.SqlSugar.Example.Basic/Volo.Abp.SqlSugar.Example.Basic.csproj` |
| 运行 Full Web 示例 | `dotnet run --project example/Volo.Abp.SqlSugar.Example.Full/Volo.Abp.SqlSugar.Example.Full.csproj` |
| 代码格式化 | `csharpier format .` |
| 清理所有 `bin` / `obj` | 使用 PowerShell 在仓库根目录执行 `Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force; & .\del-bin-obj.ps1`（执行前关闭打开 `.db` 文件的数据库工具如 `dbx`） |

### 6.2 示例 HTTP 接口调用（Basic，端口 5101）

Basic 的接口路由前缀为 `/api/warehouses`，与 Full 的仓库部分一致。根路径 `/` 会自动重定向到 `/swagger`。

| 方法 | 路径 | 参数 / 请求体 | 说明 |
|---|---|---|---|
| GET | `/api/warehouses` | Query：`keyword`、`skip=0`、`take=20` | 分页查询当前可见仓库 |
| GET | `/api/warehouses/count` | 无 | 返回当前可见仓库总数 |
| GET | `/api/warehouses/{id:guid}` | 路径参数 `id` | 按主键查询单个仓库 |
| POST | `/api/warehouses` | JSON 请求体（见下方示例，字段与 `WarehouseAppService.CreateWithStockAsync` 对应） | 创建仓库与初始库存 |
| PUT | `/api/warehouses/{id:guid}/rename` | 请求体重命名内容 | 修改名称并触发审计/并发戳更新 |
| DELETE | `/api/warehouses/{id:guid}` | 路径参数 `id` | 软删除仓库 |
| GET | `/api/warehouses/recycle-bin` | 无 | 查询回收站（`Disable<ISoftDelete>`） |
| POST | `/api/warehouses/rollback-demo` | JSON 请求体 | 演示异常冒泡触发 UOW 自动回滚 |
| POST | `/api/warehouses/rollback-demo-explicit` | JSON 请求体 | 演示捕获异常后显式回滚 |

`curl` 调用示例：

```bash
# 1. 打开 Swagger 页面（浏览器访问）
# http://localhost:5101/swagger

# 2. 查询分页列表
curl -s "http://localhost:5101/api/warehouses?keyword=&skip=0&take=20"

# 3. 查询总数
curl -s "http://localhost:5101/api/warehouses/count"

# 4. 创建仓库（请求字段名可通过 Swagger 页面查看确认，对应 code/name/sku/quantity）
curl -s -X POST "http://localhost:5101/api/warehouses" \
  -H "Content-Type: application/json" \
  -d '{"code":"WH-001","name":"上海中心仓","sku":"SKU-001","quantity":100}'

# 5. 回滚演示：方法返回后数据未落库
curl -s -X POST "http://localhost:5101/api/warehouses/rollback-demo" \
  -H "Content-Type: application/json" \
  -d '{"code":"WH-ROLLBACK"}'
```

### 6.3 示例 HTTP 接口调用（Full 增量功能与多租户，端口 5102）

Full 除包含 Basic 的 9 个仓库端点外，还增加以下端点：

| 方法 | 路径 | 说明 |
|---|---|---|
| POST | `/api/warehouses/{id:guid}/concurrency-demo` | 演示多 UOW 读取后用过期并发戳更新，预期触发并发冲突说明 |
| POST | `/api/warehouses/rollback-demo` / `rollback-demo-explicit` | 回滚演示（同 Basic） |
| GET | `/api/tenants/current` | 返回当前解析到的 `{ tenantId, warehouseCount }`，直观验证租户切换 |
| GET | `/api/events` | 获取内存事件日志（`WarehouseEventLog`），观察本地事件在 UOW 提交前后的触发 |
| POST | `/api/eventbox/outbox` | 向 Outbox 手动入队一条演示记录（JSON 含事件名称等） |
| GET | `/api/eventbox/outbox?maxCount=10` | 查询待发送 Outbox 记录（按 `CreationTime` 升序） |
| DELETE | `/api/eventbox/outbox/{id:guid}` | 按主键确认删除 Outbox 记录 |
| POST | `/api/eventbox/inbox` | 向 Inbox 入队一条演示记录（若 `MessageId` 已存在可由业务层去重） |
| GET | `/api/eventbox/inbox/exists/{messageId}` | 按 `MessageId` 检查 Inbox 是否已接收过该消息（幂等判断） |
| POST | `/api/eventbox/inbox/{id:guid}/process` | 将指定 Inbox 记录标记为已处理（更新状态与 `HandledTime`） |

**多租户请求头 `X-Tenant-Id`**：Full 通过 `TenantHeaderMiddleware` 解析请求头 `X-Tenant-Id`（值为租户 `Guid`；不传或为空表示宿主；非法 GUID 返回 HTTP 400）。该中间件仅用于示例演示，**不支持 `__tenant` Cookie，也不是生产级租户解析器**（生产环境请使用 ABP 标准多租户解析贡献者）。

`curl` 多租户与事件盒示例：

```bash
TENANT_A="11111111-1111-1111-1111-111111111111"

# 1. 查看宿主当前租户与仓库数
curl -s "http://localhost:5102/api/tenants/current"

# 2. 携带 X-Tenant-Id 查看租户 A 视角（仓库数独立统计）
curl -s "http://localhost:5102/api/tenants/current" -H "X-Tenant-Id: $TENANT_A"

# 3. 在租户 A 下创建数据，之后租户 A 可见、宿主与租户 B 不可见
curl -s -X POST "http://localhost:5102/api/warehouses" \
  -H "Content-Type: application/json" \
  -H "X-Tenant-Id: $TENANT_A" \
  -d '{"code":"WH-TA-01","name":"租户A仓库","sku":"SKU-A","quantity":5}'

# 4. 并发冲突演示（将 {id} 换成刚创建的仓库 Id）
curl -s -X POST "http://localhost:5102/api/warehouses/<仓库Guid>/concurrency-demo"

# 5. 查看事件日志（验证本地事件只在事务提交后发布）
curl -s "http://localhost:5102/api/events"

# 6. 事件盒 API 级操作（Full 已关闭后台自动发送/消费，记录不会立即被后台进程抢走）
curl -s "http://localhost:5102/api/eventbox/outbox?maxCount=10"
curl -s "http://localhost:5102/api/eventbox/inbox/exists/msg-001"
```

> `POST`/`PUT` 请求体的精确 JSON 字段名请以 Swagger UI（`http://localhost:5101/swagger` 或 `http://localhost:5102/swagger`）中显示的 Schema 为准，部分接口采用 `record` 位置参数或简单参数模型。

---

> [返回使用指南目录](./README.md) ｜ [← 上一篇：05 常见使用流程与示例](./05-tutorials.md) ｜ [下一篇：07 常见问题与排查 →](./07-troubleshooting.md)
