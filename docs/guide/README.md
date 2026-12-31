# Volo.Abp.SqlSugar 使用指南（总目录）

本目录是面向首次使用者与日常开发者的**一站式使用指南**，按主题拆分为 8 篇独立文档，避免单文件过长，方便按需查阅。

- 如果你第一次接触本项目，建议按 `01` → `02` → `05` 的顺序读，最快完成安装和第一个可运行调用。
- 各篇之间的子标题编号（如 `4.4`）与文件名前缀（`04`）一一对应，跨篇引用链接均带明确目标。
- 底层实现原理与能力适配设计细节不在本指南展开，请移步 [文档中心与架构总览](../README.md) 及 [核心能力适配详解（`features/`）](../features/01-unit-of-work.md)。

## 文档主题与范围总表

| 序号与文件 | 主题 | 覆盖范围 | 什么时候查阅 |
|---|---|---|---|
| [01-overview.md](01-overview.md) | 项目简介 | 项目定位、六大核心能力概览、与 ABP EF Core 实现的关键差异、解决方案目录结构与进阶设计文档入口 | 初次了解本项目能做什么、和 EF Core 有何区别时 |
| [02-installation.md](02-installation.md) | 环境依赖与安装步骤 | .NET 10 SDK 与运行时要求、ABP/SqlSugar 依赖版本表、源码 `ProjectReference` 集成、本地 `dotnet pack` NuGet 包集成、CPM 注意事项、安装后测试自检 | 新机器搭环境、把主库接入自己的解决方案时 |
| [03-core-modules.md](03-core-modules.md) | 核心功能模块说明 | `AbpSqlSugarModule` 与依赖注入、UOW 与共享事务规则（缓存键/事务键/属主与参与方）、`AbpSqlSugarDbContext` 成员、仓储接口与 LINQ 白名单边界、软删除过滤、多租户路由、审计与乐观并发、领域事件与事件盒机制 | 想理解某个能力的行为边界、写法和限制（例如为什么某 LINQ 方法报错）时 |
| [04-configuration.md](04-configuration.md) | 主要配置项及其含义 | `appsettings.json` 与代码方式配置连接串、多租户独立库连接串解析、`AddAbpSqlSugarDbContext` 选项（默认仓储、`ReplaceDbContext`、`Entity` 的 `BatchSize` 与 `DefaultWithDetailsFunc`）、客户端内置默认策略、Outbox/Inbox 配置开关 | 需要改连接串、配默认仓储/批量大小/详情加载、开关事件盒后台处理时 |
| [05-tutorials.md](05-tutorials.md) | 常见使用流程与操作示例 | 从零接入自有项目的 7 步最小闭环（实体、上下文、模块、应用服务、宿主）、CRUD/软删除/回收站/原生 `ISugarQueryable` 查询/并发冲突示例、Outbox/Inbox 接入流程、运行控制台/Basic/Full 自带示例 | 照着步骤敲第一版业务代码、查常用仓储写法时 |
| [06-cli-and-api.md](06-cli-and-api.md) | 命令行或接口调用方式 | 构建/测试/打包/运行示例/格式化/清理 `bin`/`obj` 命令；Basic（`5101`）与 Full（`5102`）全部 HTTP 接口表与 `curl` 示例、`X-Tenant-Id` 多租户请求头说明与演示 | 运行命令行工具、用 `curl` 或 Swagger 调示例接口验证行为时 |
| [07-troubleshooting.md](07-troubleshooting.md) | 常见问题与排查方法 | 12 类高频问题速查表（UOW 外使用异常、`[UnitOfWork]` 不生效、LINQ 抛 `NotSupportedException`、`NOT NULL` 约束、默认仓储未注册、并发异常、跨库不共享事务、事件盒表名、`RunAsync` 端口覆盖、`del-bin-obj.ps1` 文件占用、`NU1010` 等） | 编译、运行或调用示例报错时按报错关键字检索原因与解法 |
| [08-version-and-changelog.md](08-version-and-changelog.md) | 版本与变更记录说明 | `common.props` 版本号生成规则（`VersionPrefix`/`VersionSuffix`）、当前依赖版本基线、按里程碑与提交号整理的变更记录、后续版本维护约定 | 确认当前包版本、升级依赖或准备发版时 |

## 按角色快速阅读路线

- **首次接入自有项目的开发者**：`[01 项目简介](01-overview.md)` → `[02 安装与集成](02-installation.md)` → `[05 七步接入流程](05-tutorials.md)` → 遇到报错查 `[07 常见问题](07-troubleshooting.md)`。
- **想查配置参数与行为边界的开发者**：`[04 主要配置项](04-configuration.md)`（配置项速查）↔ `[03 核心功能模块](03-core-modules.md)`（机制原理解释）；需要绕过 LINQ 限制查 `[03.4 仓储与 LINQ 白名单](03-core-modules.md#34-仓储接口与-linq-白名单)`。
- **只想快速验证与调接口的人**：直接跑 `[02.5 安装后自检](02-installation.md#25-安装后自检)` 测试与 `[05.4 自带示例体验](05-tutorials.md#54-流程-d运行仓库自带示例快速体验)`，随后按 `[06 接口调用](06-cli-and-api.md)` 里的 `curl` 示例调用。
- **维护者 / 发版人员**：查阅 `[08 版本与变更记录](08-version-and-changelog.md)` 更新版本基线与变更记录，清理编译产物参考 `[06.1 CLI 命令](06-cli-and-api.md#61-常用-cli-命令)`。
