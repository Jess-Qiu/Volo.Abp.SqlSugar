using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Volo.Abp;
using Volo.Abp.Autofac;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities.Events;
using Volo.Abp.EventBus.Local;
using Volo.Abp.Modularity;
using Volo.Abp.MultiTenancy;
using Volo.Abp.SqlSugar.Example;

// 每次运行都从空库开始，便于反复观察演示输出。
// 必须在应用启动并打开数据库连接之前删除旧的 Sqlite 文件，避免文件占用与旧数据干扰计数。
if (File.Exists(WarehouseDemoModule.DatabasePath))
{
    File.Delete(WarehouseDemoModule.DatabasePath);
}

// 以 WarehouseDemoModule 为入口模块创建 ABP 控制台应用。
// UseAutofac() 将默认 DI 容器替换为 Autofac，ABP 的动态代理拦截器（尤其是 [UnitOfWork]）依赖它才能生效；
// 若缺少这一步，服务上的 [UnitOfWork] 不会被拦截，仓储将因缺少活动工作单元而报错。
var application = await AbpApplicationFactory.CreateAsync<WarehouseDemoModule>(options =>
{
    options.UseAutofac();
});

// 执行模块初始化生命周期，完成 ABP 内部服务与工作单元基础设施的启动准备。
await application.InitializeAsync();

// 用 SqlSugar CodeFirst 建表（示例没有引入任何 EF Core 迁移）。
// 由于演示库文件刚被删除重建，这里会创建 Warehouses 与 StockItems 两张表；InitTables 本身对已存在的表只会补缺而不会删表重建。
using (
    var client = new SqlSugarClient(
        new ConnectionConfig
        {
            ConfigId = "WarehouseDemo",
            DbType = DbType.Sqlite,
            ConnectionString = WarehouseDemoModule.ConnectionString,
            IsAutoCloseConnection = true,
        }
    )
)
{
    client.CodeFirst.InitTables(typeof(Warehouse), typeof(StockItem));
}

// 显式订阅本地事件（不依赖程序集扫描，便于阅读）。
// 这里同时演示两类事件：WarehouseCreatedEvent / WarehouseRenamedEvent 是聚合根手动添加的自定义领域事件，
// EntityDeletedEventData<Warehouse> 是仓储执行删除时由 ABP 实体变更事件机制自动发布的内置事件。
// 它们先暂存在当前工作单元中，待事务提交后才统一分发，因此后续回滚演示中未提交的数据不会触发事件回调。
var localEventBus = application.ServiceProvider.GetRequiredService<ILocalEventBus>();
localEventBus.Subscribe<WarehouseCreatedEvent>(e =>
{
    Console.WriteLine($"    [领域事件] 仓库已创建: {e.Code} / {e.Name}");
    return Task.CompletedTask;
});
localEventBus.Subscribe<WarehouseRenamedEvent>(e =>
{
    Console.WriteLine($"    [领域事件] 仓库已更名: {e.NewName}");
    return Task.CompletedTask;
});
localEventBus.Subscribe<EntityDeletedEventData<Warehouse>>(e =>
{
    Console.WriteLine($"    [实体事件] 仓库已删除（软删除）: {e.Entity.Name}");
    return Task.CompletedTask;
});

// 从 DI 容器解析服务与当前租户访问器：经容器解析才能拿到带 Autofac 拦截器的代理实例。
var service = application.ServiceProvider.GetRequiredService<WarehouseDemoService>();
var currentTenant = application.ServiceProvider.GetRequiredService<ICurrentTenant>();

// 步骤 1：验证同一工作单元内同时写入仓库与库存，并观察自动生成的审计字段、并发戳及提交后发布的创建事件。
Section("1. 创建工作单元：同一事务写入仓库与库存");
var warehouse = await service.CreateWarehouseWithStockAsync("WH-001", "深圳中心仓", "SKU-001", 100);
Console.WriteLine($"    Id              = {warehouse.Id}");
Console.WriteLine($"    CreationTime    = {warehouse.CreationTime:yyyy-MM-dd HH:mm:ss}");
Console.WriteLine($"    ConcurrencyStamp= {warehouse.ConcurrencyStamp}");
Console.WriteLine($"    EntityVersion   = {warehouse.EntityVersion}");

// 步骤 2：验证更新时修改审计字段自动填充、EntityVersion 递增、ConcurrencyStamp 刷新以及更名领域事件发布。
Section("2. 更新：审计字段、实体版本与并发戳自动维护");
warehouse = await service.RenameAsync(warehouse.Id, "深圳中心仓（扩建）");
Console.WriteLine($"    Name                = {warehouse.Name}");
Console.WriteLine(
    $"    LastModificationTime= {warehouse.LastModificationTime:yyyy-MM-dd HH:mm:ss}"
);
Console.WriteLine($"    EntityVersion       = {warehouse.EntityVersion}");
Console.WriteLine($"    ConcurrencyStamp    = {warehouse.ConcurrencyStamp}");

// 步骤 3：验证 IQueryable 白名单内的 Where + OrderBy + Select 能翻译成 SQL，并通过异步提供程序物化为 List。
// 当前仍处于宿主上下文，默认的多租户过滤器会保证只返回宿主侧且未软删除的仓库名称。
Section("3. LINQ 白名单查询（Where + OrderBy + Select + 异步）");
var names = await service.SearchNamesAsync("深圳");
names.ForEach(name => Console.WriteLine($"    查询结果: {name}"));

// 步骤 4：验证共享库多租户隔离——ICurrentTenant.Change 在 using 作用域内切换 TenantId，Dispose 后自动恢复宿主上下文。
// 观察点：宿主、租户 A、租户 B 各自只能统计到本租户（TenantId 匹配）的数据，租户 B 为 0，退出作用域后切回宿主。
Section("4. 多租户：共享库下的 TenantId 过滤");
Console.WriteLine($"    宿主（TenantId=null）仓库数 = {await service.CountAsync()}");
var tenantA = Guid.NewGuid();
using (currentTenant.Change(tenantA))
{
    await service.CreateWarehouseWithStockAsync("WH-A01", "租户A专属仓", "SKU-A01", 10);
    Console.WriteLine($"    租户A（{tenantA:N}）仓库数 = {await service.CountAsync()}");
}
using (currentTenant.Change(Guid.NewGuid()))
{
    Console.WriteLine($"    租户B（无任何数据）仓库数 = {await service.CountAsync()}");
}
Console.WriteLine($"    切回宿主后的仓库数 = {await service.CountAsync()}");

// 步骤 5：验证软删除将 DELETE 转为 UPDATE（保留数据行），默认查询自动过滤已删除行，关闭过滤器后可查询回收站。
// 观察点：删除后默认数量为 0，但回收站仍能查到该行并输出 IsDeleted=True、DeletionTime 与删除实体事件。
Section("5. 软删除与回收站");
await service.DeleteAsync(warehouse.Id);
Console.WriteLine($"    删除后默认查询数量 = {await service.CountAsync()}");
var recycleBin = await service.GetRecycleBinAsync();
Console.WriteLine(
    $"    Disable<ISoftDelete> 后可查到已删除数据 {recycleBin.Count} 条: {recycleBin[0].Name}"
);
Console.WriteLine(
    $"    IsDeleted={recycleBin[0].IsDeleted}, DeletionTime={recycleBin[0].DeletionTime:yyyy-MM-dd HH:mm:ss}"
);

// 步骤 6：验证业务异常触发 UOW 事务回滚——先记录调用前数量，捕获服务抛出的异常后再比较数量应保持不变。
// 注意 catch 位于服务代理调用之外，执行到这里时 UOW 拦截器已经完成事务回滚，刚插入的 WH-ROLLBACK 不会残留。
Section("6. 工作单元回滚：业务异常不留下任何数据");
var before = await service.CountAsync();
try
{
    await service.CreateThenThrowAsync("WH-ROLLBACK");
}
catch (InvalidOperationException ex)
{
    Console.WriteLine($"    捕获异常: {ex.Message}");
}
Console.WriteLine($"    回滚前数量 = {before}, 回滚后数量 = {await service.CountAsync()}");

// 步骤 7：验证乐观并发控制——两个独立 UOW 读到相同并发戳后先后更新，第二次携带过期并发戳的更新被拒绝。
Section("7. 乐观并发：过期并发戳更新被拒绝");
var concurrentTarget = await service.CreateWarehouseWithStockAsync(
    "WH-CONC",
    "并发演示仓",
    "SKU-CONC",
    1
);
Console.WriteLine($"    {await service.DemonstrateConcurrencyConflictAsync(concurrentTarget.Id)}");

Console.WriteLine();
Console.WriteLine("演示结束。Sqlite 数据库文件保留在：");
Console.WriteLine($"    {WarehouseDemoModule.DatabasePath}");
Console.WriteLine(
    "可用任意 Sqlite 工具查看 Warehouses / StockItems 两张表，验证软删除行仍在库中。"
);

// 正常关闭 ABP 应用并释放模块与容器资源。
await application.ShutdownAsync();

/// <summary>
/// 在控制台输出带分隔线的步骤标题。
/// </summary>
/// <param name="title">要显示的步骤标题文本。</param>
static void Section(string title)
{
    Console.WriteLine();
    Console.WriteLine(new string('-', 72));
    Console.WriteLine(title);
    Console.WriteLine(new string('-', 72));
}
