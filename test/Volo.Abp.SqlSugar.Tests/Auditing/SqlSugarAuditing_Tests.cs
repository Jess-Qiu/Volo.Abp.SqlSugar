using System;
using System.Linq;
using System.Threading.Tasks;
using Shouldly;
using Volo.Abp.Domain.Repositories;
using Xunit;

namespace Volo.Abp.SqlSugar.Auditing;

public class SqlSugarAuditing_Tests : SqlSugarTestBase
{
    private readonly IRepository<TestEntity, Guid> _repository;

    public SqlSugarAuditing_Tests()
    {
        _repository = GetRequiredService<IRepository<TestEntity, Guid>>();
    }

    [Fact]
    public async Task Insert_Should_Set_CreationTime_And_ConcurrencyStamp()
    {
        var entity = new TestEntity { Name = "audited" };

        await WithUnitOfWorkAsync(async () => await _repository.InsertAsync(entity));

        entity.CreationTime.ShouldNotBe(default);
        entity.ConcurrencyStamp.ShouldNotBeNullOrWhiteSpace();

        using var client = CreateIndependentClient();
        var rows = await client.Queryable<TestEntity>().Where(x => x.Id == entity.Id).ToListAsync();
        rows.Single().CreationTime.ShouldNotBe(default);
        rows.Single().ConcurrencyStamp.ShouldBe(entity.ConcurrencyStamp);
    }

    [Fact]
    public async Task Update_Should_Set_ModificationTime_Increment_Version_And_Rotate_Stamp()
    {
        var entity = new TestEntity { Name = "before" };
        await WithUnitOfWorkAsync(async () => await _repository.InsertAsync(entity));
        var originalStamp = entity.ConcurrencyStamp;
        var originalVersion = entity.EntityVersion;

        var updated = await WithUnitOfWorkAsync(async () =>
        {
            var loaded = await _repository.GetAsync(entity.Id);
            loaded.Name = "after";
            return await _repository.UpdateAsync(loaded);
        });

        updated.LastModificationTime.ShouldNotBeNull();
        updated.EntityVersion.ShouldBe(originalVersion + 1);
        updated.ConcurrencyStamp.ShouldNotBe(originalStamp);
        Guid.TryParseExact(updated.ConcurrencyStamp, "N", out _).ShouldBeTrue();
        updated.ConcurrencyStamp.Length.ShouldBe(32);

        using var client = CreateIndependentClient();
        var rows = await client.Queryable<TestEntity>().Where(x => x.Id == entity.Id).ToListAsync();
        var row = rows.Single();
        row.Name.ShouldBe("after");
        row.LastModificationTime.ShouldNotBeNull();
        row.EntityVersion.ShouldBe(updated.EntityVersion);
        row.ConcurrencyStamp.ShouldBe(updated.ConcurrencyStamp);
    }
}
