# 多租户配置 Provider（ITenantStore）示例

演示 `Volo.Abp.SqlSugar.MultiTenancy` 扩展包如何**先读取 `appsettings.json` 的 `Tenants` 节，再叠加数据库租户表 `AbpSqlSugarTenants`** 合并成生效的多租户配置，并配合 ABP `MultiTenantConnectionStringResolver` 将不同租户路由到各自独立的 Sqlite 数据库。

## 合并与覆盖规则

- `ITenantStore`（运行时路由、合并列表）先取 `appsettings.json` 顶层 `Tenants`（绑定到 ABP `AbpDefaultTenantStoreOptions.Tenants`），再叠加数据库表记录：
  - **同 `Id` 或同规范化名称冲突**：数据库记录覆盖 appsettings 记录（同一冲突只保留数据库那一条）。
  - **仅单边存在**：保留该来源的记录。
  - **appsettings 项未写 `NormalizedName`**：自动按 `Name` 规范化补齐。
- `SqlSugarTenantManager`（及 `/api/tenant-records` CRUD）只操作数据库表；数据库写入后立即失效合并缓存，删除覆盖记录后会自动回落到 appsettings 的静态配置。
- 修改 `appsettings.json`（含环境变量等 `IConfiguration` 源触发的 `IOptionsMonitor` 变更）也会立即失效合并快照缓存，下一次请求重新读取。

## 预置数据来源

- 数据库种子（写入宿主库 `tenant-store-host.db` 的 `AbpSqlSugarTenants` 表）：
  - 租户 A（ID `aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa`）→ `tenant-store-a.db`。
  - 租户 B（ID `bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb`）→ `tenant-store-b.db`。
- `appsettings.json` 静态来源：
  - 租户 `tenant-config`（ID `cccccccc-cccc-cccc-cccc-cccccccccccc`，未写 `NormalizedName`）→ `tenant-store-config.db`。

首次启动会自动创建注册表和各业务库表，并写入各自可区分的演示仓库。

## 启动

```bash
dotnet run --project example/Volo.Abp.SqlSugar.Example.TenantStore
# HTTP 地址：http://localhost:5103，Swagger：http://localhost:5103/swagger
```

## 验证步骤（curl）

```bash
BASE=http://localhost:5103
A=aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa
B=bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb
C=cccccccc-cccc-cccc-cccc-cccccccccccc

# 1. 对比：数据库表记录（2 条） vs 合并后的生效租户（3 条，含 appsettings 的 tenant-config）
curl -s "$BASE/api/tenant-records"
curl -s "$BASE/api/tenant-context/tenants"

# 2. 宿主与三个租户分别路由到各自数据库（含仅来自 appsettings 的 $C）
curl -s "$BASE/api/tenant-context/current"
curl -s -H "X-Tenant-Id: $A" "$BASE/api/tenant-context/current"
curl -s -H "X-Tenant-Id: $B" "$BASE/api/tenant-context/current"
curl -s -H "X-Tenant-Id: $C" "$BASE/api/tenant-context/current"

# 3. 数据库覆盖验证：从接口取出 A 的连接串，在数据库表写入同 Id 的 $C 指向 A 的库
DB_A=$(curl -s "$BASE/api/tenant-records" | sed -n "s/.*\"id\":\"$A\"[^}]*\"Default\":\"\([^\"]*\)\".*/\1/p")
curl -s -X POST "$BASE/api/tenant-records" -H 'Content-Type: application/json' \
  -d "{\"id\":\"$C\",\"name\":\"tenant-config\",\"isActive\":true,\"connectionStrings\":{\"Default\":\"$DB_A\"}}"

# SQL 日志演示：上述请求会触发业务库 UOW 客户端 SQL 与注册表独立客户端 SQL（日志类别 Volo.Abp.SqlSugar.SqlLogging）
# 在控制台可看到执行前（Debug）、执行后含耗时（Information）、出错（Error）三类日志，参数值已脱敏和截断。
curl -s -H "X-Tenant-Id: $A" "$BASE/api/tenant-context/current"
curl -s "$BASE/api/tenant-records"

# 再次访问 $C：连接串已切到 A 库（A 库种子行 TenantId 属于 A，按 C 过滤后 warehouseCount=0，恰好证明库已切换）
curl -s -H "X-Tenant-Id: $C" "$BASE/api/tenant-context/current"

# 4. 删除该数据库覆盖记录：$C 自动回落到 appsettings 的 tenant-store-config.db
curl -s -X DELETE "$BASE/api/tenant-records/$C"
curl -s -H "X-Tenant-Id: $C" "$BASE/api/tenant-context/current"
```

> 说明：
> - 停用租户（`isActive=false`）后，ABP 的 `TenantConfigurationProvider` 会在租户解析阶段判定其未激活；但本示例的演示中间件只调用了 `CurrentTenant.Change(tenantId)` 而未调用 `ITenantConfigurationProvider`，因此停用租户仍会通过连接串路由访问。若希望请求入口即拦截停用租户，可在 Web 项目中启用 ABP 标准多租户解析中间件（`Volo.Abp.AspNetCore.MultiTenancy`）或自行调用 `ITenantConfigurationProvider` 校验。
> - 在程序外部直接改数据库后，进程内合并缓存最迟在 `CacheDuration`（默认 5 分钟）过期后刷新；通过 `SqlSugarTenantManager` 修改或 appsettings 热更新会立即失效。
