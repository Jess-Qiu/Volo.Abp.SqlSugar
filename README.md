# Volo.Abp.SqlSugar 独立解决方案（统一包版本管理）

解决方案文件：`Volo.Abp.SqlSugar.slnx`（可被 Visual Studio / Rider / `dotnet` CLI 独立打开与构建）。

## 引用结构（当前约定）

- **主库 `src/Volo.Abp.SqlSugar`**：通过 `PackageReference` 引用公共 NuGet 包（`SqlSugarCore`、`Volo.Abp.Autofac`、`Volo.Abp.Ddd.Domain`、`Volo.Abp.Json`），**不使用项目引用**。
- **消费方（测试与示例）**：通过 `ProjectReference` 引用主库源码项目；测试/界面基础设施（`Volo.Abp.TestBase`、`Volo.Abp.Swashbuckle`）与测试框架包通过 `PackageReference` 引用；示例间通过 `ProjectReference` 引用 `Example.Shared`。

## 公共属性与版本统一继承（`Directory.Build.props`）

`Directory.Build.props` 集中管理全部项目的公共 `<PropertyGroup>` 项：

- 公共编译项：`TargetFramework=net11.0`、`LangVersion=latest`、`Nullable=enable`、`RootNamespace`（空）、`NoWarn=$(NoWarn);CS1591`；
- 打包默认：`<IsPackable>false</IsPackable>`（仅主库在自己的 `.csproj` 中显式 `<IsPackable>true</IsPackable>` 覆写）。

精简后各 `.csproj` 仅保留差异属性：
- **主库**：`IsPackable=true`、`WarningsAsErrors`、`AssemblyName`、`PackageId`、`GenerateDocumentationFile`；
- **测试**：`GenerateRuntimeConfigurationFiles=true` 与追加 `NoWarn`（`$(NoWarn);CS0436`）；
- **控制台示例**：仅 `OutputType=Exe`；
- **Basic / Full / Shared**：`<PropertyGroup>` 已整体移除（全部继承自 `Build.props`）。

## 项目自身版本统一管理（`Directory.Build.props`）

解决方案及各子项目的**项目自身版本**全部集中在 `Directory.Build.props` 中管理（唯一版本来源），各 `.csproj` 中不再声明任何版本属性：

- `<VersionPrefix>1.0.0</VersionPrefix>` / `<VersionSuffix></VersionSuffix>`：版本前缀与后缀。
- `<Version>$(VersionPrefix)$(VersionSuffix)</Version>`：版本号。
- `<AssemblyVersion>` / `<FileVersion>`：派生为四段 `1.0.0.0`。
- `<InformationalVersion>`：信息版本（SDK 按原默认行为附加源码修订哈希）。
- `<PackageVersion>`（属性）：项目打包版本，与 `$(Version)` 一致（保持现有 `1.0.0` 打包行为）。
- 链式导入上层 `Directory.Build.props`，保留仓库原有的 `IsTestProject` 判定与 `coverlet.collector` 引用配置，继承关系完整。

> 注意区分：NuGet **依赖包的版本项** `<PackageVersion Include/Update="包名" Version="..."/>` 由中央包版本管理（CPM）规范约束，**必须**保留在 `Directory.Packages.props` 中（移到 `Directory.Build.props` 会导致 NU1010 还原失败）。上述 `<PackageVersion>` 只是项目打包版本属性。

## NuGet 依赖包版本统一管理

所有直接 `PackageReference` 的 **版本号统一集中在** `Directory.Packages.props` 中维护，各 `.csproj` 内一律不写 `Version`（启用 `<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>`）。

- `<AbpPackageVersion>11.0.1</AbpPackageVersion>` 属性统一驱动 5 个 ABP 基础包（`Autofac`、`Ddd.Domain`、`Json`、`Swashbuckle`、`TestBase`），调整 ABP 版本只需改这一处属性。
- `SqlSugarCore`（`5.1.4.222`）及测试包（`Microsoft.NET.Test.Sdk`、`xunit`、`Shouldly` 等）在同一文件中用 `<PackageVersion Update="..." Version="..."/>` 集中列出/覆盖（`Volo.Abp.*` 使用 `Include`，第三方包使用 `Update`，避免与上层清单产生 NU1506 重复项警告）。
- 链式导入仓库上层中央包清单（`GetPathOfFileAbove`），未列出的其它第三方传递包继续继承仓库统一版本。
- **所有包均来自公共源 `nuget.org`**，不再使用本地 `nuget-feed` 私有源。

## 目录结构

```text
Volo.Abp.SqlSugar/
├─ Volo.Abp.SqlSugar.slnx                     # 独立解决方案
├─ Directory.Packages.props                  # 中央包版本统一管理文件
├─ src/
│  └─ Volo.Abp.SqlSugar/                     # 主库（PackageReference 引用 ABP 包）
├─ test/
│  └─ Volo.Abp.SqlSugar.Tests/               # Sqlite 集成测试（42 用例）
└─ example/
   ├─ Volo.Abp.SqlSugar.Example.Shared/      # 示例共享实体与应用服务
   ├─ Volo.Abp.SqlSugar.Example/             # 控制台示例
   ├─ Volo.Abp.SqlSugar.Example.Basic/       # Web + Swagger（端口 5101）
   └─ Volo.Abp.SqlSugar.Example.Full/        # Web + Swagger 完整版（端口 5102）
```

## 解决方案包含的项目

- `src/Volo.Abp.SqlSugar/Volo.Abp.SqlSugar.csproj`
- `test/Volo.Abp.SqlSugar.Tests/Volo.Abp.SqlSugar.Tests.csproj`
- `example/Volo.Abp.SqlSugar.Example.Shared/Volo.Abp.SqlSugar.Example.Shared.csproj`
- `example/Volo.Abp.SqlSugar.Example/Volo.Abp.SqlSugar.Example.csproj`
- `example/Volo.Abp.SqlSugar.Example.Basic/Volo.Abp.SqlSugar.Example.Basic.csproj`
- `example/Volo.Abp.SqlSugar.Example.Full/Volo.Abp.SqlSugar.Example.Full.csproj`

## 构建与运行

```bash
dotnet build Volo.Abp.SqlSugar.slnx
dotnet test test/Volo.Abp.SqlSugar.Tests/Volo.Abp.SqlSugar.Tests.csproj
dotnet run --project example/Volo.Abp.SqlSugar.Example/Volo.Abp.SqlSugar.Example.csproj
dotnet run --project example/Volo.Abp.SqlSugar.Example.Basic/Volo.Abp.SqlSugar.Example.Basic.csproj
dotnet run --project example/Volo.Abp.SqlSugar.Example.Full/Volo.Abp.SqlSugar.Example.Full.csproj
```
