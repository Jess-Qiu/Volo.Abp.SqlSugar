using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.MultiTenancy;
using Volo.Abp.SqlSugar.MultiTenancy;
using Xunit;

namespace Volo.Abp.SqlSugar.Logging;

public class SqlSugarSqlLogging_Tests : SqlSugarTestBase
{
    private SqlLoggingTestLoggerProvider? _loggerProvider;
    private readonly IRepository<TestEntity, Guid> _repository;

    private SqlLoggingTestLoggerProvider LoggerProvider =>
        _loggerProvider ??= new SqlLoggingTestLoggerProvider();

    public SqlSugarSqlLogging_Tests()
    {
        _repository = GetRequiredService<IRepository<TestEntity, Guid>>();
    }

    protected override void BeforeAddApplication(IServiceCollection services)
    {
        base.BeforeAddApplication(services);
        var provider = LoggerProvider;
        services.AddLogging(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Trace);
            builder.AddProvider(provider);
        });
        services.PostConfigure<AbpSqlSugarSqlLoggingOptions>(options =>
        {
            options.IsEnabled = true;
        });
    }

    [Fact]
    public async Task Uow_Repository_Sql_Should_Be_Logged_Through_Factory_And_Not_Override_Client_Callbacks()
    {
        LoggerProvider.Clear();

        await WithUnitOfWorkAsync(async () =>
        {
            await _repository.InsertAsync(
                new TestEntity
                {
                    Id = Guid.NewGuid(),
                    Name = "sql-log-entity",
                    Quantity = 3,
                }
            );
            var items = await _repository.GetListAsync(x => x.Name == "sql-log-entity");
            items.Count.ShouldBe(1);
        });

        var sqlLogs = LoggerProvider
            .GetLogs()
            .Where(x => x.CategoryName == AbpSqlSugarSqlLoggingInstaller.LoggerCategoryName)
            .ToList();
        var executing = sqlLogs.Where(x => x.Message.Contains("SQL executing")).ToList();
        var executed = sqlLogs.Where(x => x.Message.Contains("SQL executed")).ToList();

        executing.Count.ShouldBeGreaterThan(0);
        executing.Count.ShouldBe(executed.Count);
        executing.Any(x => x.Message.Contains("TestEntities")).ShouldBeTrue();
    }
}

public class SqlSugarTenantStoreSqlLogging_Tests
    : MultiTenancy.TenantStore.SqlSugarTenantStoreTestBase
{
    private SqlLoggingTestLoggerProvider? _loggerProvider;

    private SqlLoggingTestLoggerProvider LoggerProvider =>
        _loggerProvider ??= new SqlLoggingTestLoggerProvider();

    protected override void BeforeAddApplication(IServiceCollection services)
    {
        base.BeforeAddApplication(services);
        var provider = LoggerProvider;
        services.AddLogging(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Trace);
            builder.AddProvider(provider);
        });
        services.PostConfigure<AbpSqlSugarSqlLoggingOptions>(options =>
        {
            options.IsEnabled = true;
        });
    }

    [Fact]
    public async Task Tenant_Registry_Client_Should_Also_Emit_Sql_Logs()
    {
        var manager = GetRequiredService<SqlSugarTenantManager>();
        LoggerProvider.Clear();

        var input = new TenantConfiguration(Guid.NewGuid(), "store-log-tenant");
        input.ConnectionStrings!["Default"] = TenantAConnectionString;
        var created = await manager.CreateAsync(input);
        (await manager.GetAsync(created.Id)).ShouldNotBeNull();
        await manager.DeleteAsync(created.Id);

        var logs = LoggerProvider
            .GetLogs()
            .Where(x =>
                x.CategoryName == AbpSqlSugarSqlLoggingInstaller.LoggerCategoryName
                && x.Message.Contains("AbpSqlSugarTenants")
            )
            .ToList();

        logs.Any(x => x.Message.Contains("SQL executing")).ShouldBeTrue();
        logs.Any(x => x.Message.Contains("SQL executed")).ShouldBeTrue();
    }
}
