using System;
using System.Linq;
using System.Threading.Tasks;
using Shouldly;
using Volo.Abp.Data;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;
using Xunit;

namespace Volo.Abp.SqlSugar.Auditing;

public class SqlSugarOptimisticConcurrency_Tests : SqlSugarTestBase
{
    private readonly IRepository<TestEntity, Guid> _repository;
    private readonly IUnitOfWorkManager _unitOfWorkManager;

    public SqlSugarOptimisticConcurrency_Tests()
    {
        _repository = GetRequiredService<IRepository<TestEntity, Guid>>();
        _unitOfWorkManager = GetRequiredService<IUnitOfWorkManager>();
    }

    [Fact]
    public async Task Stale_Entity_Update_Should_Throw_And_Preserve_The_First_Write()
    {
        var entity = new TestEntity { Name = "initial" };
        await WithUnitOfWorkAsync(async () => await _repository.InsertAsync(entity));

        TestEntity first = null!;
        TestEntity second = null!;

        await WithUnitOfWorkAsync(async () =>
        {
            first = await _repository.GetAsync(entity.Id);
        });

        await WithUnitOfWorkAsync(async () =>
        {
            second = await _repository.GetAsync(entity.Id);
        });

        ReferenceEquals(first, second).ShouldBeFalse();
        first.ConcurrencyStamp.ShouldBe(second.ConcurrencyStamp);

        first.Name = "first-write";
        await WithUnitOfWorkAsync(async () => await _repository.UpdateAsync(first));

        second.Name = "stale-write";
        using (var uow = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true))
        {
            await Should.ThrowAsync<AbpDbConcurrencyException>(async () =>
                await _repository.UpdateAsync(second)
            );
        }

        using var client = CreateIndependentClient();
        var rows = await client.Queryable<TestEntity>().Where(x => x.Id == entity.Id).ToListAsync();
        var row = rows.Single();
        row.Name.ShouldBe("first-write");
        row.ConcurrencyStamp.ShouldBe(first.ConcurrencyStamp);
        row.ConcurrencyStamp.ShouldNotBe(second.ConcurrencyStamp);
    }
}
