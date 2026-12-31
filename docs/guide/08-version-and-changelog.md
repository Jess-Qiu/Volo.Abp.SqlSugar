# 08 版本与变更记录说明

> 所属系列：[使用指南](./README.md) ｜ 上一篇：[07 常见问题与排查](./07-troubleshooting.md)

### 8.1 版本号生成与修改规则

本项目版本与 NuGet 包元数据集中在根目录 `common.props`，由主库 `.csproj` 通过 `<Import Project="..\..\common.props" />` 引入，各 `.csproj` 不单独声明版本：

- `VersionPrefix`（当前 `1.0.0`）+ `VersionSuffix`（当前为空）→ `Version` / `PackageVersion`。
- `AssemblyVersion` 与 `FileVersion` 由 `$(VersionPrefix).0` 派生为四段（当前 `1.0.0.0`）。
- 发布新版本时只需修改 `common.props` 中的 `VersionPrefix`（如 `1.1.0`）或 `VersionSuffix`（如预发布标签），并重新执行 `dotnet pack`。

### 8.2 当前版本依赖基线

| 项目 | 当前基线 |
|---|---|
| 包版本 / 程序集版本 | `1.0.0` / `1.0.0.0` |
| 目标框架 `TargetFramework` | `net10.0`（`LangVersion=latest`、`Nullable=enable`） |
| ABP 包版本 `AbpPackageVersion` | `10.7.1` |
| `SqlSugarCore` | `5.1.4.222` |
| 测试驱动 `Microsoft.Data.Sqlite` | `10.0.16` |
| 当前仓库 Tag 状态 | 尚无 Git tag（下文变更记录以里程碑 + 代表提交号标识） |

### 8.3 变更记录（Changelog）

| 版本 / 基线 | 代表提交 | 主要变更内容 |
|---|---|---|
| `1.0.0`（当前基线） | `8056e34`、`add3b8f` | 目标框架升级为 `net10.0`，ABP 包版本升级到 `10.7.1`，`Microsoft.Data.Sqlite` 升级到 `10.0.16`；为主库与全部示例补齐统一风格的中文注释（并消除 `CS1574` 注释引用警告）；在 `AGENTS.md` 确立包含「自动补注释 → CSharpier 格式化 → 编译检查 → `del-bin-obj.ps1` 清理 → Git 提交推送」的提交前流程；新增 `docs/guide/` 使用指南文档集并对 `docs/` 文档做 `guide/`、`features/` 目录分类 |
| `1.0.0`（打包与文档规范） | `29371d8`、`1904d12` | 新增 `common.props` 集中管理包版本、NuGet 元数据与打包图标；重构 `README.md` 并新增 `AGENTS.md` 项目约定和 `del-bin-obj.ps1` 清理脚本；主库可打包图标打入包内 |
| `1.0.0`（初始落地） | `a73f358` 等早期提交 | 落地 ABP 到 SqlSugar 的核心适配层：UOW 与事务共享、仓储与 LINQ 白名单适配器、软删除显式过滤、多租户连接串路由、审计字段与乐观并发、实体/聚合根事件收集以及基于 SqlSugar 表的 Outbox/Inbox；提供 42 个基于 Sqlite CodeFirst 的集成测试用例，以及控制台、Basic、Full 三个可运行示例 |

> 后续维护约定：每次调整 ABP / SqlSugar / 目标框架版本或发布新 NuGet 包版本时，请同步更新本节「8.2 当前版本依赖基线」与「8.3 变更记录」，并在正式发布时打上对应的 Git tag（如 `v1.1.0`）。

---

> [返回使用指南目录](./README.md) ｜ [← 上一篇：07 常见问题与排查](./07-troubleshooting.md)
