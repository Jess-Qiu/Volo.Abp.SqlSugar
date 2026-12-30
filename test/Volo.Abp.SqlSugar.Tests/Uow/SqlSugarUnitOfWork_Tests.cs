using System;
using System.Threading.Tasks;
using Shouldly;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;
using Xunit;

namespace Volo.Abp.SqlSugar.Uow;

public class SqlSugarUnitOfWork_Tests : SqlSugarTestBase
{
    private readonly IRepository<TestEntity, Guid> _repository;
    private readonly IRepository<SecondTestEntity, Guid> _secondRepository;
    private readonly ISqlSugarDbContextProvider<SqlSugarTestDbContext> _dbContextProvider;
    private readonly IUnitOfWorkManager _unitOfWorkManager;

    public SqlSugarUnitOfWork_Tests()
    {
        _repository = GetRequiredService<IRepository<TestEntity, Guid>>();
        _secondRepository = GetRequiredService<IRepository<SecondTestEntity, Guid>>();
        _dbContextProvider = GetRequiredService<
            ISqlSugarDbContextProvider<SqlSugarTestDbContext>
        >();
        _unitOfWorkManager = GetRequiredService<IUnitOfWorkManager>();
    }

    /// <summary>
    /// 直接调用 DbContextProvider（不被 UOW 拦截器代理）时，UOW 之外必须抛异常。
    /// </summary>
    [Fact]
    public async Task DbContextProvider_Access_Without_Uow_Should_Throw()
    {
        var exception = await Should.ThrowAsync<AbpException>(async () =>
            await _dbContextProvider.GetDbContextAsync()
        );
        exception.Message.ShouldContain("unit of work");
    }

    /// <summary>
    /// ABP 的仓储基类实现了 IUnitOfWorkEnabled，在启用 Castle/Autofac 拦截的容器中，
    /// 仓储方法会被 UnitOfWorkInterceptor 自动包一层 UOW，因此不会再抛「没有工作单元」异常；
    /// 方法返回后该自动 UOW 应已结束。这一点与 EF Core 适配层的行为一致。
    /// </summary>
    [Fact]
    public async Task Repository_Call_Should_Auto_Start_Uow_In_Proxied_Container()
    {
        var client = await _repository.ToSqlSugarRepository().GetClientAsync();
        client.ShouldNotBeNull();

        var queryable = await _repository.GetSugarQueryableAsync();
        queryable.ShouldNotBeNull();

        _unitOfWorkManager.Current.ShouldBeNull("仓储方法返回后，拦截器自动开启的 UOW 应已结束");
    }

    [Fact]
    public async Task Transactional_Uow_Should_Rollback_When_Disposed_Without_Complete()
    {
        var entity = new TestEntity { Name = "rollback" };

        using (var uow = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true))
        {
            await _repository.InsertAsync(entity);
            uow.IsCompleted.ShouldBeFalse();
        }

        using var client = CreateIndependentClient();
        (await client.Queryable<TestEntity>().Where(x => x.Id == entity.Id).CountAsync()).ShouldBe(
            0
        );
    }

    [Fact]
    public async Task Transactional_Uow_Should_Commit_Inserted_Entity()
    {
        var entity = new TestEntity { Name = "commit" };

        await WithUnitOfWorkAsync(async () =>
        {
            await _repository.InsertAsync(entity);
        });

        using var client = CreateIndependentClient();
        (await client.Queryable<TestEntity>().Where(x => x.Id == entity.Id).CountAsync()).ShouldBe(
            1
        );
    }

    [Fact]
    public async Task Same_Uow_Should_Reuse_The_Same_Client()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            var first = (await _dbContextProvider.GetDbContextAsync()).Client;
            var second = (await _dbContextProvider.GetDbContextAsync()).Client;

            ReferenceEquals(first, second).ShouldBeTrue();
            first.ContextID.ShouldBe(second.ContextID);
        });
    }

    [Fact]
    public async Task Shared_Transaction_Should_Rollback_Both_DbContexts_On_Exception()
    {
        var first = new TestEntity { Name = "first" };
        var second = new SecondTestEntity { Name = "second" };

        await Should.ThrowAsync<InvalidOperationException>(async () =>
        {
            using var uow = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true);
            await _repository.InsertAsync(first);
            await _secondRepository.InsertAsync(second);
            throw new InvalidOperationException("Rollback both contexts.");
        });

        using var client = CreateIndependentClient();
        (await client.Queryable<TestEntity>().CountAsync()).ShouldBe(0);
        (await client.Queryable<SecondTestEntity>().CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task Shared_Transaction_Should_Commit_Both_DbContexts()
    {
        var first = new TestEntity { Name = "first" };
        var second = new SecondTestEntity { Name = "second" };

        await WithUnitOfWorkAsync(async () =>
        {
            await _repository.InsertAsync(first);
            await _secondRepository.InsertAsync(second);
        });

        using var client = CreateIndependentClient();
        (await client.Queryable<TestEntity>().CountAsync()).ShouldBe(1);
        (await client.Queryable<SecondTestEntity>().CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Non_Transactional_Uow_Should_Persist_Without_Complete()
    {
        var entity = new TestEntity { Name = "non-transactional" };

        using (var uow = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: false))
        {
            await _repository.InsertAsync(entity);
            uow.IsCompleted.ShouldBeFalse();
        }

        using var client = CreateIndependentClient();
        (await client.Queryable<TestEntity>().Where(x => x.Id == entity.Id).CountAsync()).ShouldBe(
            1
        );
    }
}
