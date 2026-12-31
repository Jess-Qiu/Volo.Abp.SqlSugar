# 07 常见问题与排查方法

> 所属系列：[使用指南](./README.md) ｜ 上一篇：[06 命令行与接口调用](./06-cli-and-api.md) ｜ 下一篇：[08 版本与变更记录](./08-version-and-changelog.md)

| 现象 / 报错关键字 | 常见原因 | 排查与解决办法 |
|---|---|---|
| `AbpException`：`... DbContext can only be used inside a unit of work` / Client is not initialized | 在 UOW 之外访问 `DbContext.Client` 或仓储/上下文方法；或方法未走 UOW 拦截器 | 在应用服务方法上添加 `[UnitOfWork]`（确保拦截器生效），或通过 `IUnitOfWorkManager` 显式开启 UOW 块，并始终经 `ISqlSugarDbContextProvider<T>` 在 UOW 内取上下文 |
| `[UnitOfWork]` 不生效（写一半失败但部分数据已落库；调用未开启事务） | ① 宿主未调用 `UseAutofac()`；② 方法不是 `public virtual`；③ 类未实现 `IUnitOfWorkEnabled`（也未继承 `ApplicationService`）；④ 直接用 `new` 创建服务而非从 DI 获取代理 | 宿主启用 `builder.Host.UseAutofac()`（控制台用 `UseAutofac()` 创建应用）；方法改 `public virtual`；类实现 `IUnitOfWorkEnabled`；从 DI 解析服务 |
| 查询抛出 `NotSupportedException`（包含方法名如 `GroupBy`、`Contains`、`Last`） | 使用了 `IQueryable` 白名单之外的 LINQ 操作，或 `Skip`/`Take` 传入了非恒定表达式 | 检查是否在 `GetQueryableAsync()` 后链了非白名单方法；改用 `GetSugarQueryableAsync()` 获取原生 SqlSugar `ISugarQueryable` 执行复杂查询（Join/GroupBy 等） |
| 插入报错：数据库 `NOT NULL` 约束失败（`TenantId`、`CreatorId`、`DeletionTime` 等） | 可空字段在 C# 中是 `Guid?`/`DateTime?`，但 SqlSugar 默认映射成 `NOT NULL` 列，或旧库表结构未更新 | 给可空字段加 `[SugarColumn(IsNullable = true)]`；开发期演示库可删除重建表，正式环境通过迁移同步列可空性 |
| 注入 `IRepository<MyEntity, Guid>` 失败（DI 找不到服务） | ① 实体不在上下文 `GetEntityTypes()` 返回列表里（默认只扫**上下文同程序集**带 `[SugarTable]` 的类型）；② 未调用 `AddDefaultRepositories` 或 `includeAllEntities` 未开；③ 实体/应用服务在共享程序集但未注册到 DI | 显式覆写 `GetEntityTypes()` 列出实体或确认标注 `[SugarTable]`；调用 `options.AddDefaultRepositories(includeAllEntities: true)`；对跨程序集服务调用 `context.Services.AddAssemblyOf<WarehouseAppService>()` 注册 |
| 更新时抛出 `AbpDbConcurrencyException` | 两个请求/UOW 并发修改同一行，后提交者持有的 `ConcurrencyStamp` 已不是数据库最新值 | 属于预期乐观锁行为。捕获后重新读取最新实体，合并业务改动再重试更新；不要在更新前用新值覆盖 `ConcurrencyStamp` |
| 跨两个上下文写数据，其中一个失败但另一个提交了 | ① 两个上下文连接串不同（事务键按连接串 SHA-256 计算，不同连接串不共享事务）；② 其中一处写操作在非事务 UOW（如 HTTP GET 默认非事务）或独立 UOW 中执行；③ 绕过仓储自行 `new SqlSugarClient` | 确保需要原子性的写操作处于同一个事务型 `[UnitOfWork]` 内；使用同一连接串路由到同一数据库；不要绕过仓储/UOW 自建客户端 |
| 启动或运行报「找不到表 `AbpEventOutbox` / `AbpEventInbox`」或反之 | 只建了业务表没建事件盒表；或以为表名是 `EventOutbox` 而实际是带前缀的 `AbpEventOutbox` | CodeFirst 建表时包含 `OutgoingEventRecord`、`IncomingEventRecord`；默认表名前缀为 `Abp`（受 `AbpCommonDbProperties.DbTablePrefix` 影响），若改前缀需同步调整或重建表 |
| 修改了 `launchSettings.json` 的 `applicationUrl` 端口，运行后仍监听 `5101`/`5102`（或报端口占用） | 示例的 `Program.cs` 中写死了 `app.RunAsync("http://localhost:5101")`（Full 为 `5102`），显式 URL 参数会覆盖 `launchSettings.json` 的端口 | 直接访问 `http://localhost:5101`（或 `5102`）；如需改端口，修改对应示例 `Program.cs` 中的 `RunAsync` 参数，或关闭占用该端口的旧进程 |
| `del-bin-obj.ps1` 提示删除失败、警告文件或目录被占用 | 数据库查看工具（如 `dbx`）打开了 `bin` 下的 `.db` 文件，或其进程工作目录停留在 `bin` 子目录内；或 Visual Studio / MSBuild 后台节点占用并重建 `obj` | 关闭 `dbx` 中打开的该 `.db` 标签页并**完全退出 `dbx` 程序**（仅关标签页可能因工作目录未释放仍锁住空目录）；关闭占用进程后重跑清理脚本 |
| NuGet 还原报错 `NU1010`（找不到包版本） | 启用了 CPM 中央包版本管理，但 `.csproj` 或 `Directory.Packages.props` 缺少对应 `<PackageVersion>` 定义（例如把 `Update` 写在无上层清单的环境里且漏了兜底 `Include`） | 确认根目录 `Directory.Packages.props` 中同时包含该包的 `<PackageVersion>` 定义；`.csproj` 的 `PackageReference` 不写 `Version` |
| 沙箱或受限网络下 `dotnet build` 还原阶段失败/卡住，但包其实已还原 | NuGet 还原内置凭据组件探测云元数据地址（如 `169.254.169.254`）触发网络权限限制 | 已还原过依赖的情况下使用 `dotnet build Volo.Abp.SqlSugar.slnx --no-restore` 跳过还原阶段 |

---

> [返回使用指南目录](./README.md) ｜ [← 上一篇：06 命令行与接口调用](./06-cli-and-api.md) ｜ [下一篇：08 版本与变更记录 →](./08-version-and-changelog.md)
