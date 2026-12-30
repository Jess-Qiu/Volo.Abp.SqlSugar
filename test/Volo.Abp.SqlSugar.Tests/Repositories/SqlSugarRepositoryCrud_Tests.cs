using System;
using System.Linq;
using System.Threading.Tasks;
using Shouldly;
using Volo.Abp.Domain.Repositories;
using Xunit;

namespace Volo.Abp.SqlSugar.Repositories;

public class SqlSugarRepositoryCrud_Tests : SqlSugarTestBase
{
    private readonly IRepository<TestEntity, Guid> _repository;

    public SqlSugarRepositoryCrud_Tests()
    {
        _repository = GetRequiredService<IRepository<TestEntity, Guid>>();
    }

    [Fact]
    public async Task Insert_Should_Generate_Id_And_Return_The_Entity()
    {
        var entity = new TestEntity { Name = "created", Quantity = 1 };

        var inserted = await WithUnitOfWorkAsync(async () => await _repository.InsertAsync(entity));

        inserted.ShouldBeSameAs(entity);
        inserted.Id.ShouldNotBe(Guid.Empty);

        using var client = CreateIndependentClient();
        var rows = await client
            .Queryable<TestEntity>()
            .Where(x => x.Id == inserted.Id)
            .ToListAsync();
        rows.Single().Name.ShouldBe("created");
    }

    [Fact]
    public async Task Get_Find_List_Count_And_Predicate_Find_Should_Work()
    {
        var first = new TestEntity { Name = "alpha", Quantity = 1 };
        var second = new TestEntity { Name = "beta", Quantity = 2 };

        await WithUnitOfWorkAsync(async () =>
        {
            await _repository.InsertAsync(first);
            await _repository.InsertAsync(second);
        });

        await WithUnitOfWorkAsync(async () =>
        {
            (await _repository.GetAsync(first.Id)).Name.ShouldBe("alpha");
            (await _repository.FindAsync(second.Id))!.Name.ShouldBe("beta");
            (await _repository.FindAsync(Guid.NewGuid())).ShouldBeNull();
            (await _repository.GetListAsync(includeDetails: false)).Count.ShouldBe(2);
            (await _repository.GetCountAsync()).ShouldBe(2);
            (await _repository.FindAsync(x => x.Quantity == 2))!.Id.ShouldBe(second.Id);
            (await _repository.FindAsync(x => x.Quantity == 99)).ShouldBeNull();
        });
    }

    [Fact]
    public async Task Paged_List_Should_Sort_And_Reject_Invalid_Sorting()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            await _repository.InsertManyAsync(
                new[]
                {
                    new TestEntity { Name = "alpha" },
                    new TestEntity { Name = "gamma" },
                    new TestEntity { Name = "beta" },
                }
            );
        });

        await WithUnitOfWorkAsync(async () =>
        {
            var page = await _repository.GetPagedListAsync(0, 2, "Name desc");
            page.Select(x => x.Name).ToArray().ShouldBe(new[] { "gamma", "beta" });

            var nextPage = await _repository.GetPagedListAsync(
                1,
                2,
                "Name asc",
                includeDetails: false
            );
            nextPage.Select(x => x.Name).ToArray().ShouldBe(new[] { "beta", "gamma" });

            await Should.ThrowAsync<ArgumentException>(async () =>
                await _repository.GetPagedListAsync(0, 10, "Name desc; DROP TABLE TestEntities")
            );
        });
    }

    [Fact]
    public async Task Update_Should_Persist_Changes()
    {
        var entity = new TestEntity { Name = "before", Quantity = 1 };
        await WithUnitOfWorkAsync(async () => await _repository.InsertAsync(entity));

        var updated = await WithUnitOfWorkAsync(async () =>
        {
            var loaded = await _repository.GetAsync(entity.Id);
            loaded.Name = "after";
            loaded.Quantity = 2;
            return await _repository.UpdateAsync(loaded);
        });

        updated.Name.ShouldBe("after");

        using var client = CreateIndependentClient();
        var rows = await client.Queryable<TestEntity>().Where(x => x.Id == entity.Id).ToListAsync();
        rows.Single().Name.ShouldBe("after");
        rows.Single().Quantity.ShouldBe(2);
    }

    [Fact]
    public async Task Many_Insert_Update_And_Delete_Should_Work()
    {
        var entities = new[]
        {
            new TestEntity { Name = "one", Quantity = 1 },
            new TestEntity { Name = "two", Quantity = 2 },
            new TestEntity { Name = "three", Quantity = 3 },
        };

        await WithUnitOfWorkAsync(async () =>
        {
            await _repository.InsertManyAsync(entities);
            entities.ShouldAllBe(x => x.Id != Guid.Empty);

            foreach (var entity in entities)
            {
                entity.Quantity += 10;
            }

            await _repository.UpdateManyAsync(entities);
            await _repository.DeleteManyAsync(entities);
        });

        await WithUnitOfWorkAsync(async () =>
        {
            (await _repository.GetListAsync()).ShouldBeEmpty();
        });

        using var client = CreateIndependentClient();
        var rows = await client.Queryable<TestEntity>().ToListAsync();
        rows.Count.ShouldBe(3);
        rows.ShouldAllBe(x => x.IsDeleted);
        rows.Select(x => x.Quantity).OrderBy(x => x).ToArray().ShouldBe(new[] { 11, 12, 13 });
    }

    [Fact]
    public async Task Predicate_Delete_And_DeleteDirect_Should_Use_Soft_And_Physical_Delete()
    {
        var softDeleted = new TestEntity { Name = "soft", Quantity = 1 };
        var physicallyDeleted = new TestEntity { Name = "physical", Quantity = 2 };
        var retained = new TestEntity { Name = "retained", Quantity = 3 };

        await WithUnitOfWorkAsync(async () =>
        {
            await _repository.InsertManyAsync(new[] { softDeleted, physicallyDeleted, retained });
            await _repository.DeleteAsync(x => x.Quantity == 1);
            await _repository.DeleteDirectAsync(x => x.Quantity == 2);
        });

        using var client = CreateIndependentClient();
        var rows = await client.Queryable<TestEntity>().ToListAsync();
        rows.Count.ShouldBe(2);
        rows.Single(x => x.Id == softDeleted.Id).IsDeleted.ShouldBeTrue();
        rows.ShouldNotContain(x => x.Id == physicallyDeleted.Id);
        rows.Single(x => x.Id == retained.Id).IsDeleted.ShouldBeFalse();
    }
}
