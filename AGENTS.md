# 项目约定（AGENTS.md）

本文件定义本项目通用的开发协作与工程约定，适用于所有开发者及 AI 编程助手（不限特定工具）。
项目功能介绍、目录结构与运行方式见 [README.md](README.md)。

## Git 提交规范

- Git 提交信息（commit message）以及分支说明、PR 标题与描述一律使用**中文**。
- 主分支为 `main`，远程仓库：`https://gitee.com/jessqiu/volo-abp-sqlsugar.git`（remote 名称 `origin`）。

### 提交前流程（严格按顺序执行）

在执行任何 Git 提交（`git commit`）并推送（`git push`）之前，必须在仓库根目录按以下顺序依次执行，**前一步失败必须立即停止后续所有步骤（包括格式化、编译、清理、提交与推送），并给出明确的失败步骤与原因提示**：

1. **自动添加代码注释**：按照下文「代码注释格式规范」为本次变更涉及的 `.cs` 文件补齐缺失的注释。
   - 只补缺、不覆盖：已有 `<summary>` 保留原文，仅补缺失的 `<param>`/`<returns>` 等要素，不批量重写已有英文注释；语义拿不准时不编造。
   - 跳过 `bin/`、`obj/`、`*.g.cs`、自动生成代码与纯测试样板；只允许改动注释行，**严禁改动任何代码语句**（完成后先 `git diff` 核对为纯注释变更，再进入下一步）。
2. **代码格式化**：执行 `csharpier format .`（格式化失败或未找到 `csharpier` 命令时立即停止并提示）。
3. **编译检查**：执行 `dotnet build Volo.Abp.SqlSugar.slnx`（编译报错或新增 `CS1570`/`CS1572`/`CS1574` 等 XML 注释错误警告时立即停止并提示，不清理、不提交；沙箱环境下若 NuGet 还原探测 `169.254.169.254` 触发权限拦截，可经用户确认后使用 `--no-restore`）。
4. **清理产物**：编译成功后，在仓库根目录使用 PowerShell 执行 `del-bin-obj.ps1`（如 PowerShell 工具中 `Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force; & .\del-bin-obj.ps1`；脚本按当前工作目录扫描，不可在 Bash 中嵌套调用 `powershell`）。脚本对部分删除失败仅输出 `Write-Warning` 而非非零退出码，执行后需确认无失败警告、目标 `bin`/`obj` 已清理；清理失败立即停止并提示。
5. **Git 提交并推送**：确认以上步骤全部成功后，才执行 `git add` / `git commit`（中文提交信息）与 `git push`。清理完成后到提交前不得再次构建项目（避免重新生成 `bin`/`obj`）。

## 开发流程

- 开发类需求（新功能、改造、重构、修 bug 方案）遵循「方案先行」：先给出实现思路、改动范围与风险点，经确认后再编写或修改代码。

## 代码注释格式规范

### 1. 适用范围

| 对象 | 要求 | 形式与说明 |
|---|---|---|
| 公开/内部类、接口、结构体、记录 | 必须 | XML `<summary>`，说明职责定位与核心约束（线程安全、生命周期归属等） |
| 公开/受保护方法（含接口方法） | 必须 | XML `<summary>` + 参数/返回值要素；接口实现或重写且语义完全一致时可写 `/// <inheritdoc />` |
| 公开/受保护构造函数 | 必须 | XML `<summary>` + `<param>` |
| 公开属性（非自解释属性） | 必须 | XML `<summary>`；取值语义特殊时可加 `<value>`（如 `null` 代表宿主） |
| 枚举类型及枚举项 | 必须 | XML `<summary>`，枚举项说明含义与触发条件 |
| 私有/内部辅助方法 | 按需 | 参数/返回语义不明显或含非平凡算法时补 XML 注释；简单直白方法可省略 |
| 复杂逻辑块 | 必须（行内注释） | 非直观事务/并发/回滚边界、SQL 方言或表达式树拼装、多层嵌套分支/循环、魔数与边界处理：在代码块**上方**写 `//`，解释「为什么」与约束，多阶段流程可用 `// 1. ...` `// 2. ...` |
| 普通直白代码行 | 不要求 | 禁止逐行复述代码（如对 `count++` 写「计数器加一」） |
| 豁免项 | 不要求 | `override`、标准方法重写（`ToString` 等）、简单 DTO 属性、测试方法（可用简短意图说明） |

### 2. 要素与固定标签顺序

XML 文档注释标签严格按以下顺序输出（没有的要素省略，不留空标签）：

1. `<summary>`：一句话动宾结构功能说明（如「获取当前 UOW 的 SqlSugar 客户端。」），不写「这个方法用来……」。
2. `<typeparam name="T">`：泛型参数含义与约束，按声明顺序逐个书写。
3. `<param name="xxx">`：参数含义、取值范围与可空语义（`null` 代表什么）；`name` 必须与形参名完全一致（避免 `CS1572`）；`CancellationToken` 统一写 `取消异步操作的令牌。`。
4. `<returns>`：非 `void` 方法必填；返回 `Task`/`Task<T>` 时描述异步完成后的结果或语义（统一写「异步任务，完成后返回……」或「表示异步操作的 `Task`」，或同成员内一致），并说明 `null`/空集合含义。
5. `<value>`：属性需补充取值约定时使用。
6. `<exception cref="...">`：重要业务异常（如 `AbpDbConcurrencyException`、`NotSupportedException`）；`cref` 仅在编译器可解析时写，否则用 `<c>...</c>`（避免 `CS1574`）。
7. `<remarks>`：前置条件、副作用、UOW/事务边界、线程安全与性能注意事项；多段落用 `<para>`。
8. `<example>`：仅对外复杂非自明 API 可选提供，代码包在 `<code>...</code>` 中。

### 3. 书写风格与排版

- **语言**：正文统一中文（已有英文注释不批量重写），类名/方法名/SQL 关键字等标识符保留英文；英文标识符与中文之间留一个空格。
- **标点**：`<summary>`、`<param>`、`<returns>`、`<remarks>` 正文末尾统一中文句号「。」；同一枚举内枚举项标点保持一致。
- **XML 合法性**：正文中 `<`、`>`、`&` 必须转义为 `&lt;`、`&gt;`、`&amp;`（防 `CS1570`）；引用类型/成员用 `<see cref="..."/>`，代码片段或字面值用 `<c>...</c>`，不用 Markdown 反引号。
- **XML 注释排版**：统一三行块写法（`/// <summary>`、正文、`</summary>` 各占一行），`///` 与声明首字符列对齐（4 空格缩进层级），标签属性间单空格；不手工按 80/100 列硬折行，交由随后的 `csharpier format .`（默认行宽 100）统一排版。
- **行内注释**：一律单行 `//`（多行连续写），置于被说明代码块正上方、缩进与下一行代码对齐；不使用块尾注释（极短括号标记除外），不用 `/* ... */` 写业务注释，不用装饰分隔线，不保留注释掉的废弃代码。
- **禁止事项**：注释中不写作者/日期/修改记录；不写无背景的空泛 `TODO`。

### 4. 标准示例

```csharp
/// <summary>
/// 根据主键获取实体，默认应用软删除与多租户过滤。
/// </summary>
/// <param name="id">实体主键值，不能为空。</param>
/// <param name="cancellationToken">取消异步操作的令牌。</param>
/// <returns>异步任务，完成后返回匹配的实体；若不存在或已被软删除则返回 <c>null</c>。</returns>
/// <exception cref="AbpException">当前不在活动工作单元（UOW）上下文中时抛出。</exception>
public async Task<TEntity?> FindAsync(
    object id,
    CancellationToken cancellationToken = default
)
{
    // 显式拼接软删除与租户过滤，而不依赖 SqlSugar 全局 QueryFilter，
    // 以保证 IDataFilter.Disable<T>() 的作用域语义只影响当前查询。
    var query = await GetSugarQueryableAsync();
    return await query.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
}
```

## 项目引用结构约定

- **主库 `src/Volo.Abp.SqlSugar`**：通过 `PackageReference` 引用公共 NuGet 包（`SqlSugarCore`、`Volo.Abp.Autofac`、`Volo.Abp.Ddd.Domain`、`Volo.Abp.Json`），**不使用对 ABP/SqlSugar 源码的项目引用**。
- **扩展库 `src/Volo.Abp.SqlSugar.MultiTenancy`**：通过 `ProjectReference` 引用主库源码项目、`PackageReference` 引用 `Volo.Abp.MultiTenancy`，同样不使用 ABP/SqlSugar 源码项目引用。
- **测试与示例（消费方）**：通过 `ProjectReference` 引用主库源码项目；测试/界面基础设施（`Volo.Abp.TestBase`、`Volo.Abp.Swashbuckle`）与测试框架包通过 `PackageReference` 引用；示例项目间通过 `ProjectReference` 引用 `Example.Shared`。
- 不直接复用 SqlSugar 自带的 `SugarUnitOfWork`、`SimpleClient<T>`、`ITenant`/`[Tenant]`、`IsLogic()` 逻辑删除来替代 ABP 实现，避免两套 UOW/多租户/软删除语义叠加。

## 公共属性与版本继承（`Directory.Build.props` / `common.props`）

公共编译与打包属性放在根目录 `Directory.Build.props`；项目版本号与 NuGet 包元数据集中放在根目录 `common.props`，由可打包项目的 `.csproj` 通过 `<Import Project="..\..\common.props" />` 引入（各 `.csproj` 不重复声明）：

- 公共编译项：`TargetFramework=net10.0`、`LangVersion=latest`、`Nullable=enable`、空 `RootNamespace`、`NoWarn=$(NoWarn);CS1591`（在 `Directory.Build.props`）。
- 打包默认：`<IsPackable>false</IsPackable>`（在 `Directory.Build.props`），主库与可打包扩展库（如 `Volo.Abp.SqlSugar.MultiTenancy`）在自己的 `.csproj` 中显式 `<IsPackable>true</IsPackable>` 覆写并导入 `common.props`。
- 版本统一来源（在 `common.props`）：`VersionPrefix`（当前 `1.0.0`）+ `VersionSuffix` → `Version` → `AssemblyVersion` / `FileVersion` / `InformationalVersion` / `PackageVersion`（属性），派生为四段 `1.0.0.0`。各 `.csproj` 不声明任何版本属性。
- NuGet 包元数据（在 `common.props`）：`Authors`、`Company`、`Copyright`、`Description`、`PackageTags`、`RepositoryUrl`、`RepositoryType`、`PackageLicenseExpression`、`PackageIcon`（包内图标路径，需由对应 `.csproj` 用 `<None ... Pack="true" PackagePath="..." />` 打入包内）；各 `.csproj` 如需覆盖，在 `<Import>` 之后声明同名属性即可。
- 各 `.csproj` 只保留差异属性：
  - 主库：`IsPackable=true`、`WarningsAsErrors`（Nullable）、`AssemblyName`、`PackageId`、`GenerateDocumentationFile`；
  - MultiTenancy 扩展库：与主库相同，另可在 `<Import>` 后覆盖 `Description`；
  - 测试：`GenerateRuntimeConfigurationFiles=true` 及追加 `NoWarn`（`$(NoWarn);CS0436`）；
  - 控制台示例：`OutputType=Exe`；
  - Basic / Full / TenantStore / Shared：无 `<PropertyGroup>`，全部继承。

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
