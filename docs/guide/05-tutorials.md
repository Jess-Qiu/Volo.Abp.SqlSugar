# 05 常见使用流程与操作示例

> 所属系列：[使用指南](./README.md) ｜ 上一篇：[04 主要配置项](./04-configuration.md) ｜ 下一篇：[06 命令行与接口调用](./06-cli-and-api.md)

### 5.1 流程 A：从零接入自有项目最小闭环（7 步）

以下示例以 Sqlite 演示一个商品实体 `Product` 的最小可用接入。

**第 1 步：准备项目引用**

业务项目 `.csproj` 引用主库，并确保宿主使用 `Volo.Abp.Autofac`（Web 项目使用 `Volo.Abp.AspNetCore.Mvc` 与 `Volo.Abp.Autofac`）：

```xml
<ItemGroup>
  <ProjectReference Include="..\..\src\Volo.Abp.SqlSugar\Volo.Abp.SqlSugar.csproj" />
  <PackageReference Include="Volo.Abp.Autofac" />
</ItemGroup>
```

**第 2 步：定义实体**

建议直接实现 ABP 接口（如 `IAggregateRoot<Guid>` / `IEntity<Guid>`），由仓储识别接口织入审计/软删除/并发逻辑；注意 SqlSugar 主键与可空列映射：

```csharp
using SqlSugar;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Entities.Auditing;

[SugarTable("Products")]
public class Product : IEntity<Guid>, IHasCreationTime, ISoftDelete
{
    [SugarColumn(IsPrimaryKey = true)]
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public decimal Price { get; set; }

    public DateTime CreationTime { get; set; }

    public bool IsDeleted { get; set; }

    public Product()
    {
        EntityHelper.TrySetTenantId(this); // 若实现 IMultiTenant，构造函数中按当前租户初始化 TenantId
    }

    // ABP IEntity / IKeyedObject 约定
    public object?[] GetKeys() => new object?[] { Id };
    public string? GetObjectKey() => Id.ToString();
}
```

> 注意：若实体实现 `IMultiTenant`（多租户字段 `Guid? TenantId`），必须给 `TenantId` 加上 `[SugarColumn(IsNullable = true)]`，`CreatorId`、`DeletionTime` 等可空列同理；否则 CodeFirst 会生成 `NOT NULL` 列，导致宿主侧（`TenantId = null`）插入失败。

**第 3 步：定义逻辑数据库上下文**

```csharp
using System;
using System.Collections.Generic;
using SqlSugar;
using Volo.Abp.Data;
using Volo.Abp.SqlSugar;

[ConnectionStringName("Default")]
public class AppDbContext : AbpSqlSugarDbContext
{
    public override DbType DbType => DbType.Sqlite;

    public override IReadOnlyList<Type> GetEntityTypes()
    {
        // 显式列出实体，避免实体在其他程序集时默认扫描遗漏
        return new[] { typeof(Product) };
    }
}
```

**第 4 步：模块声明与 DI 注册**

```csharp
using Microsoft.Extensions.DependencyInjection;
using Volo.Abp;
using Volo.Abp.Autofac;
using Volo.Abp.Data;
using Volo.Abp.Modularity;
using Volo.Abp.SqlSugar;

[DependsOn(
    typeof(AbpSqlSugarModule),
    typeof(AbpAutofacModule)
)]
public class AppModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.Configure<AbpDbConnectionOptions>(options =>
        {
            options.ConnectionStrings.Default = "Data Source=demo.db";
        });

        context.Services.AddAbpSqlSugarDbContext<AppDbContext>(options =>
        {
            options.AddDefaultRepositories(includeAllEntities: true);
            options.Entity<Product>(e =>
            {
                e.BatchSize = 500;
            });
        });
    }

    public override void OnApplicationInitialization(ApplicationInitializationContext context)
    {
        // 启动建表（生产环境也可改为迁移工具执行）；建表用独立短生命周期 client 即可
        using var db = new SqlSugarClient(new ConnectionConfig
        {
            DbType = DbType.Sqlite,
            ConnectionString = "Data Source=demo.db",
            IsAutoCloseConnection = true
        });
        db.CodeFirst.InitTables(typeof(Product));
    }
}
```

**第 5 步：编写应用服务（让 `[UnitOfWork]` 生效）**

拦截生效的三个关键条件：**类可被约定式 DI 注册（实现 `ITransientDependency` 或继承 `ApplicationService`）且实现 `IUnitOfWorkEnabled`、被拦截方法是 `public virtual`、调用方从 DI 获取的是代理对象（不要 `new`）**。

```csharp
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Linq;
using Volo.Abp.Uow;

public class ProductAppService : ITransientDependency, IUnitOfWorkEnabled
{
    private readonly IRepository<Product, Guid> _products;
    private readonly IAsyncQueryableProvider _asyncQueryable;

    public ProductAppService(
        IRepository<Product, Guid> products,
        IAsyncQueryableProvider asyncQueryable)
    {
        _products = products;
        _asyncQueryable = asyncQueryable;
    }

    [UnitOfWork]
    public virtual async Task<Product> CreateAsync(string name, decimal price)
    {
        var product = new Product { Name = name, Price = price };
        await _products.InsertAsync(product);
        return product; // 方法正常返回时 UOW 拦截器自动提交事务
    }

    [UnitOfWork]
    public virtual async Task<List<Product>> GetPageAsync(string? keyword, int skip = 0, int take = 20)
    {
        var query = await _products.GetQueryableAsync();
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            query = query.Where(p => p.Name.Contains(keyword));
        }
        return await _asyncQueryable.ToListAsync(
            query.OrderBy(p => p.Name).Skip(skip).Take(take));
    }
}
```

**第 6 步：启动宿主（务必启用 Autofac）**

```csharp
// Web 项目 Program.cs 关键片段：
var builder = WebApplication.CreateBuilder(args);
builder.Host.UseAutofac(); // 关键：不启用 Autofac 时 Castle 拦截器不工作，[UnitOfWork] 不会生效
await builder.AddApplicationAsync<AppModule>();
var app = builder.Build();
await app.InitializeApplicationAsync();
await app.RunAsync("http://localhost:5000");
```

控制台程序同样需使用 Autofac 的 `AbpApplicationFactory.CreateAsync<AppModule>(options => options.UseAutofac())` 创建应用（参考 `example/Volo.Abp.SqlSugar.Example/Program.cs`）。

**第 7 步：从 DI 解析服务并调用**

```csharp
var service = app.ServiceProvider.GetRequiredService<ProductAppService>();
var created = await service.CreateAsync("测试商品", 99.5m);
var page = await service.GetPageAsync("测试", 0, 20);
```

### 5.2 流程 B：常用数据访问操作示例

**CRUD、软删除与回收站**

```csharp
// 查询（自动带 IsDeleted == false 与当前租户过滤）
var entity = await _products.FindAsync(id);
var exists = await _products.AnyAsync(p => p.Price > 100);

// 更新（自动刷新审计、EntityVersion、新并发戳，并按原并发戳做并发校验）
entity!.Name = "新名称";
await _products.UpdateAsync(entity);

// 软删除（转为 UPDATE IsDeleted = true）
await _products.DeleteAsync(entity.Id);

// 回收站：临时关闭软删除过滤
using (_dataFilter.Disable<ISoftDelete>())
{
    var deletedItems = await _products.GetListAsync();
}

// 物理删除（不走软删除、不发实体事件）
await _products.DeleteDirectAsync(entity);
```

**原生 `ISugarQueryable` 逃生舱（Join / 复杂排序 / Includes）**

```csharp
using Volo.Abp.Domain.Repositories; // GetSugarQueryableAsync 扩展方法所在命名空间

// 方式 1：在 IRepository 上直接扩展调用（内部仍会自动拼接软删除与多租户过滤）
var nativeQuery = await _products.GetSugarQueryableAsync();
var result = await nativeQuery
    .Where(p => p.Price >= 50)
    .OrderByDescending(p => p.Price)
    .Take(50)
    .ToListAsync();

// 方式 2：注入 ISqlSugarRepository<TEntity> 后直接获取原生查询与客户端
// Task<ISqlSugarClient> clientTask = ... // 通过 GetClientAsync() 获取，禁止手动 Dispose
```

**乐观并发冲突处理**

`AbpDbConcurrencyException`（`Volo.Abp.Domain.Entities` 命名空间）通常在两个并发请求同时修改同一行时抛出。推荐处理方式：重新从数据库读取最新实体，合并业务修改后重试 `UpdateAsync`，而不是强行覆盖他人修改。

### 5.3 流程 C：接入 Outbox / Inbox 事件盒

1. 让数据库上下文继承两个标记接口（接口默认属性自动提供 `Client.Queryable<OutgoingEventRecord>()` / `IncomingEventRecord`，一般无需额外写代码）：

   ```csharp
   using Volo.Abp.SqlSugar.DistributedEvents;

   [ConnectionStringName("Default")]
   public class AppDbContext : AbpSqlSugarDbContext, IHasSqlSugarEventOutbox, IHasSqlSugarEventInbox
   {
       public override DbType DbType => DbType.Sqlite;
       public override IReadOnlyList<Type> GetEntityTypes() => new[] { typeof(Product) };
   }
   ```

2. 按 [事件盒配置（4.4 节）](./04-configuration.md#44-事件盒outbox--inbox配置) 配置 `Outboxes`/`Inboxes` 的 `UseSqlSugar<AppDbContext>()`。
3. 在 CodeFirst 建表中**同时加入两张事件盒表实体**：

   ```csharp
   db.CodeFirst.InitTables(
       typeof(Product),
       typeof(OutgoingEventRecord),
       typeof(IncomingEventRecord)
   );
   ```

4. 业务中像平常一样发布 ABP 分布式事件：配置了 Outbox 后，分布式事件会在当前 UOW 事务内先写入 `AbpEventOutbox` 表，随业务数据一起提交，再由后台发送器投递到消息队列并确认删除记录。

### 5.4 流程 D：运行仓库自带示例快速体验

按以下顺序体验最直观（三个示例互不依赖，可任选其一）：

1. **控制台示例**（无 HTTP 端口，终端直接看 7 个阶段输出）：

   ```bash
   dotnet run --project example/Volo.Abp.SqlSugar.Example/Volo.Abp.SqlSugar.Example.csproj
   ```

   输出依次演示：① 同事务写仓库与库存并发布事件 → ② 更新审计与版本 → ③ 白名单 LINQ 查询 → ④ 多租户隔离 → ⑤ 软删除与回收站 → ⑥ 异常触发整体回滚 → ⑦ 过期并发戳抛 `AbpDbConcurrencyException`。每次运行自动删除并重建输出目录下的 `warehouse-demo.db`。

2. **Basic Web 示例**（聚焦 CRUD、分页、回收站与两种回滚演示）：

   ```bash
   dotnet run --project example/Volo.Abp.SqlSugar.Example.Basic/Volo.Abp.SqlSugar.Example.Basic.csproj
   ```

   浏览器打开 `http://localhost:5101/swagger`。数据库文件为输出目录下的 `warehouse-basic.db`（仅在文件不存在时自动建表）。

3. **Full Web 示例**（覆盖多租户请求头隔离、并发冲突、事件日志、Outbox/Inbox API 级操作）：

   ```bash
   dotnet run --project example/Volo.Abp.SqlSugar.Example.Full/Volo.Abp.SqlSugar.Example.Full.csproj
   ```

   浏览器打开 `http://localhost:5102/swagger`。启动时每次都会检查并补齐 `Warehouse`、`StockItem`、`OutgoingEventRecord`、`IncomingEventRecord` 四张表（对应 `AbpEventOutbox`、`AbpEventInbox`）。

---

> [返回使用指南目录](./README.md) ｜ [← 上一篇：04 主要配置项](./04-configuration.md) ｜ [下一篇：06 命令行与接口调用 →](./06-cli-and-api.md)
