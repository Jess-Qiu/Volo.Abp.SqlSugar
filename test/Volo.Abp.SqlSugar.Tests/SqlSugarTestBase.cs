using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Volo.Abp.Data;
using Volo.Abp.Testing;
using Volo.Abp.Uow;

namespace Volo.Abp.SqlSugar;

/// <summary>
/// SqlSugar 集成测试基座：
/// 每个测试方法（xUnit 会为每个方法创建新的测试类实例）使用独立的临时 Sqlite 文件库，
/// 避免并行测试相互影响；表结构通过 SqlSugar CodeFirst 在应用初始化后创建。
/// </summary>
public abstract class SqlSugarTestBase : AbpIntegratedTest<SqlSugarTestModule>
{
    private readonly string _databasePath = Path.Combine(
        Path.GetTempPath(),
        $"abp-sqlsugar-tests-{Guid.NewGuid():N}.db"
    );

    protected string ConnectionString => $"Data Source={_databasePath}";

    protected override void BeforeAddApplication(IServiceCollection services)
    {
        services.Configure<AbpDbConnectionOptions>(options =>
        {
            options.ConnectionStrings.Default = ConnectionString;
        });
    }

    /// <summary>
    /// 使用 Autofac 容器构建测试宿主。默认容器不包含 ABP 的 Castle 动态代理，
    /// [UnitOfWork] 等拦截器不会生效（服务方法内将没有 Current UOW）。
    /// </summary>
    protected override void SetAbpApplicationCreationOptions(AbpApplicationCreationOptions options)
    {
        options.UseAutofac();
    }

    protected override void AfterInitialize()
    {
        using var client = CreateIndependentClient();
        client.CodeFirst.InitTables(typeof(TestEntity), typeof(SecondTestEntity));
    }

    /// <summary>
    /// 创建一个不经过 ABP UOW 的独立 client，用于初始化与结果校验。
    /// </summary>
    protected virtual SqlSugarClient CreateIndependentClient()
    {
        return new SqlSugarClient(
            new ConnectionConfig
            {
                ConfigId = "SqlSugarTests",
                DbType = DbType.Sqlite,
                ConnectionString = ConnectionString,
                IsAutoCloseConnection = true,
            }
        );
    }

    protected virtual async Task WithUnitOfWorkAsync(
        Func<Task> action,
        bool isTransactional = true,
        bool requiresNew = true
    )
    {
        using var uow = GetRequiredService<IUnitOfWorkManager>()
            .Begin(requiresNew: requiresNew, isTransactional: isTransactional);

        await action();
        await uow.CompleteAsync();
    }

    protected virtual async Task<TResult> WithUnitOfWorkAsync<TResult>(
        Func<Task<TResult>> action,
        bool isTransactional = true,
        bool requiresNew = true
    )
    {
        using var uow = GetRequiredService<IUnitOfWorkManager>()
            .Begin(requiresNew: requiresNew, isTransactional: isTransactional);

        var result = await action();
        await uow.CompleteAsync();
        return result;
    }

    public override void Dispose()
    {
        base.Dispose();

        try
        {
            if (File.Exists(_databasePath))
            {
                File.Delete(_databasePath);
            }
        }
        catch (IOException)
        {
            // 临时文件删除失败不影响测试结果，操作系统会清理临时目录。
        }
    }
}
