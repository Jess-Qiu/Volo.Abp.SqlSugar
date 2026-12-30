using System;
using System.Linq;
using System.Threading.Tasks;
using Shouldly;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Xunit;

namespace Volo.Abp.SqlSugar.DataFiltering;

public class SqlSugarSoftDelete_Tests : SqlSugarTestBase
{
    private readonly IRepository<TestEntity, Guid> _repository;
    private readonly IDataFilter _dataFilter;

    public SqlSugarSoftDelete_Tests()
    {
        _repository = GetRequiredService<IRepository<TestEntity, Guid>>();
        _dataFilter = GetRequiredService<IDataFilter>();
    }

    [Fact]
    public async Task Delete_Should_Mark_Row_Filter_It_And_Support_Disabling_The_Filter()
    {
        var entity = new TestEntity { Name = "soft-delete" };
        await WithUnitOfWorkAsync(async () => await _repository.InsertAsync(entity));

        await WithUnitOfWorkAsync(async () =>
        {
            var loaded = await _repository.GetAsync(entity.Id);
            await _repository.DeleteAsync(loaded);
        });

        using (var client = CreateIndependentClient())
        {
            var rows = await client
                .Queryable<TestEntity>()
                .Where(x => x.Id == entity.Id)
                .ToListAsync();
            var row = rows.Single();
            row.IsDeleted.ShouldBeTrue();
            row.DeletionTime.ShouldNotBeNull();
        }

        await WithUnitOfWorkAsync(async () =>
        {
            (await _repository.GetListAsync()).ShouldBeEmpty();
            await Should.ThrowAsync<EntityNotFoundException>(async () =>
                await _repository.GetAsync(entity.Id)
            );

            using (_dataFilter.Disable<ISoftDelete>())
            {
                var includingDeleted = await _repository.GetListAsync();
                includingDeleted.Count.ShouldBe(1);
                includingDeleted.Single().Id.ShouldBe(entity.Id);
            }

            (await _repository.GetListAsync()).ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task DeleteDirect_Should_Physically_Remove_The_Row()
    {
        var entity = new TestEntity { Name = "hard-delete" };
        await WithUnitOfWorkAsync(async () => await _repository.InsertAsync(entity));

        await WithUnitOfWorkAsync(async () =>
        {
            await _repository.DeleteDirectAsync(x => x.Id == entity.Id);
        });

        using var client = CreateIndependentClient();
        (await client.Queryable<TestEntity>().Where(x => x.Id == entity.Id).CountAsync()).ShouldBe(
            0
        );
    }
}
