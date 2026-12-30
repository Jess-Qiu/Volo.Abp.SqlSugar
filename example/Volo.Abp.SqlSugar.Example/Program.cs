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
if (File.Exists(WarehouseDemoModule.DatabasePath))
{
    File.Delete(WarehouseDemoModule.DatabasePath);
}

var application = await AbpApplicationFactory.CreateAsync<WarehouseDemoModule>(options =>
{
    options.UseAutofac();
});

await application.InitializeAsync();

// 用 SqlSugar CodeFirst 建表（示例没有引入任何 EF Core 迁移）。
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

var service = application.ServiceProvider.GetRequiredService<WarehouseDemoService>();
var currentTenant = application.ServiceProvider.GetRequiredService<ICurrentTenant>();

Section("1. 创建工作单元：同一事务写入仓库与库存");
var warehouse = await service.CreateWarehouseWithStockAsync("WH-001", "深圳中心仓", "SKU-001", 100);
Console.WriteLine($"    Id              = {warehouse.Id}");
Console.WriteLine($"    CreationTime    = {warehouse.CreationTime:yyyy-MM-dd HH:mm:ss}");
Console.WriteLine($"    ConcurrencyStamp= {warehouse.ConcurrencyStamp}");
Console.WriteLine($"    EntityVersion   = {warehouse.EntityVersion}");

Section("2. 更新：审计字段、实体版本与并发戳自动维护");
warehouse = await service.RenameAsync(warehouse.Id, "深圳中心仓（扩建）");
Console.WriteLine($"    Name                = {warehouse.Name}");
Console.WriteLine(
    $"    LastModificationTime= {warehouse.LastModificationTime:yyyy-MM-dd HH:mm:ss}"
);
Console.WriteLine($"    EntityVersion       = {warehouse.EntityVersion}");
Console.WriteLine($"    ConcurrencyStamp    = {warehouse.ConcurrencyStamp}");

Section("3. LINQ 白名单查询（Where + OrderBy + Select + 异步）");
var names = await service.SearchNamesAsync("深圳");
names.ForEach(name => Console.WriteLine($"    查询结果: {name}"));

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

await application.ShutdownAsync();

static void Section(string title)
{
    Console.WriteLine();
    Console.WriteLine(new string('-', 72));
    Console.WriteLine(title);
    Console.WriteLine(new string('-', 72));
}
