# 项目约定（AGENTS.md）

本文件定义本项目通用的开发协作与工程约定，适用于所有开发者及 AI 编程助手（不限特定工具）。
项目功能介绍、目录结构与运行方式见 [README.md](README.md)。

## Git 提交规范

- Git 提交信息（commit message）以及分支说明、PR 标题与描述一律使用**中文**。
- 主分支为 `main`，远程仓库：`https://gitee.com/jessqiu/volo-abp-sqlsugar.git`（remote 名称 `origin`）。

### 提交前流程（严格按顺序执行）

在执行任何 Git 提交（`git commit`）并推送（`git push`）之前，必须在仓库根目录按以下顺序依次执行，**前一步失败必须立即停止后续所有步骤（包括提交与推送），并给出明确的失败步骤与原因提示**：

1. **代码格式化**：执行 `csharpier format .`（格式化失败或未找到 `csharpier` 命令时立即停止并提示）。
2. **编译检查**：执行 `dotnet build Volo.Abp.SqlSugar.slnx`（编译报错时立即停止并提示，不清理、不提交）。
3. **清理产物**：编译成功后执行 `powershell -ExecutionPolicy Bypass -File ./del-bin-obj.ps1`（必须在仓库根目录执行，因脚本按当前工作目录扫描 `bin`/`obj`）。脚本对部分删除失败仅输出 `Write-Warning` 而非非零退出码，执行后需确认无失败警告、目标 `bin`/`obj` 已清理；清理失败立即停止并提示。
4. **Git 提交并推送**：确认以上步骤全部成功后，才执行 `git add` / `git commit`（中文提交信息）与 `git push`。清理完成后到提交前不得再次构建项目（避免重新生成 `bin`/`obj`）。

## 开发流程

- 开发类需求（新功能、改造、重构、修 bug 方案）遵循「方案先行」：先给出实现思路、改动范围与风险点，经确认后再编写或修改代码。

## 项目引用结构约定

- **主库 `src/Volo.Abp.SqlSugar`**：通过 `PackageReference` 引用公共 NuGet 包（`SqlSugarCore`、`Volo.Abp.Autofac`、`Volo.Abp.Ddd.Domain`、`Volo.Abp.Json`），**不使用对 ABP/SqlSugar 源码的项目引用**。
- **测试与示例（消费方）**：通过 `ProjectReference` 引用主库源码项目；测试/界面基础设施（`Volo.Abp.TestBase`、`Volo.Abp.Swashbuckle`）与测试框架包通过 `PackageReference` 引用；示例项目间通过 `ProjectReference` 引用 `Example.Shared`。
- 不直接复用 SqlSugar 自带的 `SugarUnitOfWork`、`SimpleClient<T>`、`ITenant`/`[Tenant]`、`IsLogic()` 逻辑删除来替代 ABP 实现，避免两套 UOW/多租户/软删除语义叠加。

## 公共属性与版本继承（`Directory.Build.props` / `common.props`）

公共编译与打包属性放在根目录 `Directory.Build.props`；项目版本号与 NuGet 包元数据集中放在根目录 `common.props`，由可打包项目的 `.csproj` 通过 `<Import Project="..\..\common.props" />` 引入（各 `.csproj` 不重复声明）：

- 公共编译项：`TargetFramework=net10.0`、`LangVersion=latest`、`Nullable=enable`、空 `RootNamespace`、`NoWarn=$(NoWarn);CS1591`（在 `Directory.Build.props`）。
- 打包默认：`<IsPackable>false</IsPackable>`（在 `Directory.Build.props`），仅主库在自己的 `.csproj` 中显式 `<IsPackable>true</IsPackable>` 覆写并导入 `common.props`。
- 版本统一来源（在 `common.props`）：`VersionPrefix`（当前 `1.0.0`）+ `VersionSuffix` → `Version` → `AssemblyVersion` / `FileVersion` / `InformationalVersion` / `PackageVersion`（属性），派生为四段 `1.0.0.0`。各 `.csproj` 不声明任何版本属性。
- NuGet 包元数据（在 `common.props`）：`Authors`、`Company`、`Copyright`、`Description`、`PackageTags`、`RepositoryUrl`、`RepositoryType`、`PackageLicenseExpression`、`PackageIcon`（包内图标路径，需由对应 `.csproj` 用 `<None ... Pack="true" PackagePath="..." />` 打入包内）；各 `.csproj` 如需覆盖，在 `<Import>` 之后声明同名属性即可。
- 各 `.csproj` 只保留差异属性：
  - 主库：`IsPackable=true`、`WarningsAsErrors`（Nullable）、`AssemblyName`、`PackageId`、`GenerateDocumentationFile`；
  - 测试：`GenerateRuntimeConfigurationFiles=true` 及追加 `NoWarn`（`$(NoWarn);CS0436`）；
  - 控制台示例：`OutputType=Exe`；
  - Basic / Full / Shared：无 `<PropertyGroup>`，全部继承。

> 注意区分：MSBuild 属性 `<PackageVersion>` 是「本项目打包版本」，由 `Directory.Build.props` 管理；`<PackageVersion Include/Update="包名" Version="..."/>` 是「NuGet 依赖包版本项」，属于 CPM 规范，**必须**放在 `Directory.Packages.props` 中，移到 `Directory.Build.props` 会导致 NU1010 还原失败。

## NuGet 依赖包版本管理（`Directory.Packages.props`）

- 启用中央包版本管理（`<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>`），所有直接 `PackageReference` 的 `.csproj` 内**一律不写 `Version`**。
- 所有 `<PackageVersion>` 项必须在 `Directory.Packages.props` 中有对应定义，否则触发 NU1010。
- ABP 基础包版本由 `<AbpPackageVersion>`（当前 `10.7.1`）统一驱动，调整 ABP 版本只改这一处属性。
- 所有包均来自公共源 `nuget.org`，不使用本地私有源（如 `nuget-feed`）。

## 实现与测试注意事项

- `IQueryable` 适配基于白名单（`SqlSugarQueryProvider`）：白名单外的 LINQ 方法应抛出带明确信息的 `NotSupportedException`，禁止悄悄生成错误 SQL；扩充白名单需同步补充集成测试。
- 软删除、多租户过滤在查询构建处显式拼接 `Where`（`SqlSugarRepositoryFilterer`），不依赖 SqlSugar 全局 `QueryFilter`。
- 写操作即执行 SQL（无 ChangeTracker / `SaveChanges`），一致性由 UOW 事务提交/回滚保证（`SqlSugarDatabaseApi` 不实现 `ISupportsSavingChanges`）。
- 测试使用 Sqlite 临时文件库（CodeFirst 建表），测试宿主需通过 `UseAutofac()` 启用 ABP 拦截器，否则 `[UnitOfWork]` 不生效。
