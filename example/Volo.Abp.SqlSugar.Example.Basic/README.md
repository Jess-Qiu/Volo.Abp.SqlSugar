# Volo.Abp.SqlSugar.Example.Basic

ASP.NET Core Web API + Swagger 的 SqlSugar 适配层基础示例：CRUD、工作单元与**自动提交**、两种回滚方式。与 `Volo.Abp.SqlSugar.Example.Full`（多租户/领域事件/Outbox 等）共用 `Volo.Abp.SqlSugar.Example.Shared`。

## 运行

```bash
dotnet run --project example/Volo.Abp.SqlSugar.Example.Basic/Volo.Abp.SqlSugar.Example.Basic.csproj
```

- 地址：`http://localhost:5101`
- Swagger UI：`http://localhost:5101/swagger`（根路径自动跳转），OpenAPI 文档：`/swagger/v1/swagger.json`
- 数据库：输出目录下的 `warehouse-basic.db`，首次启动用 SqlSugar `CodeFirst` 建表，数据跨重启保留；需要空白环境时先停止进程再删除该文件。
- 宿主使用 Autofac（`builder.Host.UseAutofac()`），这是 `[UnitOfWork]` 拦截器生效的前提。

## 端点与已验证的调用示例

```bash
BASE=http://localhost:5101

# 创建（同一 UOW 写仓库与库存；服务端没有任何 Complete 调用，请求成功即自动提交）
curl -s -X POST "$BASE/api/warehouses" \
  -H 'Content-Type: application/json' \
  -d '{"code":"WH-001","name":"Host Warehouse","sku":"SKU-001","quantity":100}'
# 响应包含 Id、CreationTime、ConcurrencyStamp、EntityVersion

curl -s "$BASE/api/warehouses/count"                 # 1
curl -s "$BASE/api/warehouses?keyword=Host"          # LINQ 白名单查询
curl -s -X PUT "$BASE/api/warehouses/<id>/rename" \
  -H 'Content-Type: application/json' -d '{"newName":"Host Warehouse Renamed"}'
curl -s "$BASE/api/warehouses/recycle-bin"           # 软删除回收站（Disable<ISoftDelete>）
curl -s -X DELETE "$BASE/api/warehouses/<id>"
```

查询参数含中文时需 URL 编码，例如 `keyword=%E6%B7%B1%E5%9C%B3`（深圳）。

## 回滚语义（本示例最重要的两个演示）

### 1. 异常冒泡：`POST /api/warehouses/rollback-demo`

服务方法插入后抛 `InvalidOperationException`，Action **不做任何 try/catch**，ABP 返回 HTTP 500：

```bash
curl -s "$BASE/api/warehouses/count"                                   # before
curl -s -o /dev/null -w '%{http_code}\n' -X POST \
  "$BASE/api/warehouses/rollback-demo" \
  -H 'Content-Type: application/json' -d '"WH-FAIL-1"'                  # 500
curl -s "$BASE/api/warehouses/count"                                   # 与 before 相同，未提交
```

**原因**：ABP 只在请求正常完成时提交工作单元；异常冒泡到请求管道即回滚。
**反例**：若在 Action 内 try/catch 并返回 200，请求被视为成功，ABP 会正常提交（本示例早期版本就是这样踩坑的）。

### 2. 显式回滚：`POST /api/warehouses/rollback-demo-explicit`

业务代码必须自己吞掉异常时，在服务内 `catch` 后调用 `IUnitOfWork.RollbackAsync()`：

```bash
curl -s -X POST "$BASE/api/warehouses/rollback-demo-explicit" \
  -H 'Content-Type: application/json' -d '"WH-FAIL-2"'
# {"before":2,"after":2,"rolledBack":true}
```

对应实现：`Volo.Abp.SqlSugar.Example.Shared/WarehouseAppService.cs` 的 `CreateThenThrowWithExplicitRollbackAsync`。

## 文件说明

| 文件 | 作用 |
|---|---|
| `Program.cs` | Autofac 宿主、MVC、`AddApplicationAsync`、Swagger/Swagger UI、端口 5101 |
| `WarehouseBasicModule.cs` | 模块依赖、连接串、`AddAbpSqlSugarDbContext`、`AddAbpSwaggerGen`、CodeFirst 建表；`AddAssemblyOf<WarehouseAppService>()` 注册共享程序集服务 |
| `WarehousesController.cs` | CRUD、回收站、两种回滚演示端点 |

## 与 Full 示例的差异

Basic 只覆盖「CRUD + UOW + 回滚」；多租户请求头、领域事件日志、乐观并发、Outbox/Inbox 见 [Full 示例 README](../Volo.Abp.SqlSugar.Example.Full/README.md)（端口 5102）。接入步骤与接口说明见 [使用指南](../../docs/guide/README.md)，适配层设计见 [文档中心](../../docs/README.md)。
