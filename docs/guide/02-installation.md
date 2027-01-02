# 02 环境依赖与安装步骤

> 所属系列：[使用指南](./README.md) ｜ 上一篇：[01 项目简介](./01-overview.md) ｜ 下一篇：[03 核心功能模块](./03-core-modules.md)

### 2.1 环境要求

- **.NET SDK**：**10.0 或更高版本**（目标框架 `net10.0`；高版本 SDK 亦可编译 `net10.0`，但运行程序需本机已安装 .NET 10 运行时）。可用 `dotnet --list-sdks` 与 `dotnet --list-runtimes` 确认。
- **NuGet 源**：包均来自公共源 `nuget.org`（默认已配置，无需私有源）。SqlSugar 数据库驱动随 `SqlSugarCore` 传递引入。
- **数据库**：无需额外安装数据库即可体验与运行测试（默认使用 Sqlite 文件库，建表由 SqlSugar `CodeFirst` 完成）。接入 SqlServer / MySQL / PostgreSQL / Oracle 时只需把上下文的 `DbType` 和连接串改为对应类型。

### 2.2 核心依赖版本

| 依赖 | 当前版本 | 说明 |
|---|---|---|
| `Volo.Abp.*`（Autofac / Ddd.Domain / Json / MultiTenancy / Swashbuckle / TestBase） | `10.7.1` | 由 `Directory.Packages.props` 的 `<AbpPackageVersion>` 统一驱动 |
| `SqlSugarCore` | `5.1.4.222` | ORM 核心包 |
| `Microsoft.Data.Sqlite` | `10.0.16` | 测试与示例使用的 Sqlite 驱动（与 .NET 10 对齐） |

### 2.3 方式一：源码集成（本地与二次开发推荐）

1. 克隆仓库并进入目录：

   ```bash
   git clone https://github.com/Jess-Qiu/Volo.Abp.SqlSugar.git
   cd Volo.Abp.SqlSugar
   ```

2. 还原并构建解决方案，确认环境正常：

   ```bash
   dotnet restore Volo.Abp.SqlSugar.slnx
   dotnet build Volo.Abp.SqlSugar.slnx
   ```

3. 在你的业务项目中通过 `ProjectReference` 引用主库（如需数据库与配置文件合并的多租户存储，可同时引用扩展库）：

   ```xml
   <!-- 你的业务项目.csproj -->
   <ItemGroup>
     <ProjectReference Include="path/to/Volo.Abp.SqlSugar/src/Volo.Abp.SqlSugar/Volo.Abp.SqlSugar.csproj" />
     <!-- 可选：数据库驱动 ITenantStore（合并 appsettings Tenants 与租户表） -->
     <ProjectReference Include="path/to/Volo.Abp.SqlSugar/src/Volo.Abp.SqlSugar.MultiTenancy/Volo.Abp.SqlSugar.MultiTenancy.csproj" />
   </ItemGroup>
   ```

4. 按需添加宿主/测试包引用：
   - Web 或控制台宿主（需要拦截器使 `[UnitOfWork]` 生效）：添加 `Volo.Abp.Autofac`。
   - Web + Swagger 示例：添加 `Volo.Abp.Swashbuckle`。
   - 编写集成测试：添加 `Volo.Abp.TestBase`。

   > **中央包版本管理（CPM）注意**：如果仓库或你的项目启用了 `ManagePackageVersionsCentrally`，`.csproj` 中的 `PackageReference` **不要写 `Version`**，包版本统一放在 `Directory.Packages.props` 的 `<PackageVersion Include="包名" Version="..." />` 中，否则会触发 `NU1010` 还原失败。

### 2.4 方式二：NuGet 包引用

当前仓库有两个可打包项目（`Volo.Abp.SqlSugar` 主库与可选扩展库 `Volo.Abp.SqlSugar.MultiTenancy`），尚未发布到公共 NuGet 源，本地集成有两种做法：

**（A）本地打包成 `.nupkg` 使用**

1. 在仓库根目录执行打包（按需保留主库或两个都打包）：

   ```bash
   dotnet pack src/Volo.Abp.SqlSugar/Volo.Abp.SqlSugar.csproj -c Release
   dotnet pack src/Volo.Abp.SqlSugar.MultiTenancy/Volo.Abp.SqlSugar.MultiTenancy.csproj -c Release
   ```

   产物默认分别输出在各自项目的 `bin/Release/` 目录（如 `Volo.Abp.SqlSugar.1.0.0.nupkg`、`Volo.Abp.SqlSugar.MultiTenancy.1.0.0.nupkg`）。

2. 在业务项目的 `NuGet.Config` 中添加本地包目录为包源（或直接执行 `dotnet nuget add source <本地目录> -n local-sqlsugar`），然后在业务项目中引用：

   ```xml
   <ItemGroup>
     <PackageReference Include="Volo.Abp.SqlSugar" Version="1.0.0" />
     <!-- 可选：仅在使用 SqlSugar ITenantStore 扩展时需要 -->
     <PackageReference Include="Volo.Abp.SqlSugar.MultiTenancy" Version="1.0.0" />
     <PackageReference Include="Volo.Abp.Autofac" Version="10.7.1" />
   </ItemGroup>
   ```

**（B）发布到公共源后标准引用**

后续包发布到公共 NuGet 源后，直接执行 `dotnet add package Volo.Abp.SqlSugar`（按需加 `dotnet add package Volo.Abp.SqlSugar.MultiTenancy`）即可。

### 2.5 安装后自检

运行集成测试，验证本机环境、拦截器、事务与数据库方言均正常：

```bash
dotnet test test/Volo.Abp.SqlSugar.Tests/Volo.Abp.SqlSugar.Tests.csproj
```

预期输出：`失败: 0`（全部通过；当前版本共 53 个测试）。
