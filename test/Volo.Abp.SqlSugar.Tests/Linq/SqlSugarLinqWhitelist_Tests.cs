using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Shouldly;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Linq;
using Xunit;

namespace Volo.Abp.SqlSugar.Linq;

public class SqlSugarLinqWhitelist_Tests : SqlSugarTestBase
{
    private readonly IRepository<TestEntity, Guid> _repository;
    private readonly IAsyncQueryableProvider _asyncProvider;

    public SqlSugarLinqWhitelist_Tests()
    {
        _repository = GetRequiredService<IRepository<TestEntity, Guid>>();
        _asyncProvider = GetRequiredService<IAsyncQueryableProvider>();
    }

    [Fact]
    public async Task Should_Filter_Order_Page_And_Project()
    {
        await SeedAsync();

        await WithUnitOfWorkAsync(async () =>
        {
            var queryable = await _repository.GetQueryableAsync();

            var page = queryable
                .Where(x => x.Quantity >= 2)
                .OrderBy(x => x.Quantity)
                .ThenByDescending(x => x.Name)
                .Skip(1)
                .Take(2)
                .ToList();

            page.Select(x => x.Name).ShouldBe(new[] { "alpha", "epsilon" });

            var descending = queryable
                .OrderByDescending(x => x.Quantity)
                .ThenBy(x => x.Name)
                .Take(2)
                .Select(x => x.Name)
                .ToList();
            descending.ShouldBe(new[] { "delta", "epsilon" });

            var projection = queryable
                .Where(x => x.Name == "beta")
                .Select(x => new { x.Name, x.Quantity })
                .Single();
            projection.Name.ShouldBe("beta");
            projection.Quantity.ShouldBe(2);
        });
    }

    [Fact]
    public async Task Synchronous_Terminals_Should_Match_Linq_Semantics()
    {
        await SeedAsync();

        await WithUnitOfWorkAsync(async () =>
        {
            var query = await _repository.GetQueryableAsync();

            query.Count().ShouldBe(5);
            query.Count(x => x.Quantity == 2).ShouldBe(2);
            query.LongCount().ShouldBe(5L);
            query.Any(x => x.Quantity > 3).ShouldBeTrue();
            query.Any(x => x.Quantity > 4).ShouldBeFalse();
            query.All(x => x.Quantity > 0).ShouldBeTrue();
            query.All(x => x.Quantity > 1).ShouldBeFalse();

            query.OrderBy(x => x.Name).First().Name.ShouldBe("alpha");
            query.First(x => x.Name == "beta").Quantity.ShouldBe(2);
            query.FirstOrDefault(x => x.Name == "missing").ShouldBeNull();
            query.Single(x => x.Name == "gamma").Quantity.ShouldBe(1);
            query.SingleOrDefault(x => x.Name == "missing").ShouldBeNull();
            Should.Throw<InvalidOperationException>(() => query.Single(x => x.Quantity == 2));
            Should.Throw<InvalidOperationException>(() => query.SingleOrDefault());
            Should.Throw<InvalidOperationException>(() => query.First(x => x.Name == "missing"));
            Should.Throw<InvalidOperationException>(() => query.Single(x => x.Name == "missing"));

            query.Min(x => x.Quantity).ShouldBe(1);
            query.Max(x => x.Quantity).ShouldBe(4);
            query.Sum(x => x.Quantity).ShouldBe(12);
            query.Average(x => x.Quantity).ShouldBe(2.4d, 0.000001d);
            query.Select(x => x.Quantity).Min().ShouldBe(1);
            query.Select(x => x.Quantity).Max().ShouldBe(4);
            query.Select(x => x.Quantity).Sum().ShouldBe(12);
            query.Select(x => x.Quantity).Average().ShouldBe(2.4d, 0.000001d);

            query.ToList().Count.ShouldBe(5);
            query.ToArray().Length.ShouldBe(5);
            ((IEnumerable<TestEntity>)query).Count().ShouldBe(5);
        });
    }

    [Fact]
    public async Task Asynchronous_Provider_Should_Execute_The_Whitelisted_Query()
    {
        await SeedAsync();

        await WithUnitOfWorkAsync(async () =>
        {
            var query = await _repository.GetQueryableAsync();
            _asyncProvider.CanExecute(query).ShouldBeTrue();
            _asyncProvider.CanExecute(new List<TestEntity>().AsQueryable()).ShouldBeFalse();

            (await _asyncProvider.ToListAsync(query.OrderBy(x => x.Name)))
                .Select(x => x.Name)
                .ShouldBe(new[] { "alpha", "beta", "delta", "epsilon", "gamma" });
            (await _asyncProvider.ToArrayAsync(query)).Length.ShouldBe(5);
            (await _asyncProvider.CountAsync(query)).ShouldBe(5);
            (await _asyncProvider.CountAsync(query, x => x.Quantity == 2)).ShouldBe(2);
            (await _asyncProvider.LongCountAsync(query)).ShouldBe(5L);
            (await _asyncProvider.LongCountAsync(query, x => x.Quantity > 1)).ShouldBe(4L);
            (await _asyncProvider.AnyAsync(query)).ShouldBeTrue();
            (await _asyncProvider.AnyAsync(query, x => x.Quantity > 4)).ShouldBeFalse();
            (await _asyncProvider.AllAsync(query, x => x.Quantity > 0)).ShouldBeTrue();

            (await _asyncProvider.FirstAsync(query.OrderBy(x => x.Name))).Name.ShouldBe("alpha");
            (await _asyncProvider.FirstAsync(query, x => x.Name == "beta")).Quantity.ShouldBe(2);
            (
                await _asyncProvider.FirstOrDefaultAsync(query, x => x.Name == "missing")
            ).ShouldBeNull();
            (await _asyncProvider.SingleAsync(query, x => x.Name == "gamma")).Quantity.ShouldBe(1);
            (
                await _asyncProvider.SingleOrDefaultAsync(query, x => x.Name == "missing")
            ).ShouldBeNull();
            await Should.ThrowAsync<InvalidOperationException>(async () =>
                await _asyncProvider.SingleOrDefaultAsync(query, x => x.Quantity == 2)
            );

            (await _asyncProvider.MinAsync(query, x => x.Quantity)).ShouldBe(1);
            (await _asyncProvider.MaxAsync(query, x => x.Quantity)).ShouldBe(4);
            (await _asyncProvider.SumAsync(query, x => x.Quantity)).ShouldBe(12);
            (await _asyncProvider.AverageAsync(query, x => x.Quantity)).ShouldBe(2.4d, 0.000001d);

            var quantities = query.Select(x => x.Quantity);
            (await _asyncProvider.MinAsync(quantities)).ShouldBe(1);
            (await _asyncProvider.MaxAsync(quantities)).ShouldBe(4);
            (await _asyncProvider.SumAsync(quantities)).ShouldBe(12);
            (await _asyncProvider.AverageAsync(quantities)).ShouldBe(2.4d, 0.000001d);
        });
    }

    [Fact]
    public async Task Non_Whitelisted_Linq_Should_Point_To_The_Native_Query_Escape_Hatch()
    {
        await SeedAsync();

        await WithUnitOfWorkAsync(async () =>
        {
            var query = await _repository.GetQueryableAsync();

            var groupBy = Should.Throw<NotSupportedException>(() => query.GroupBy(x => x.Quantity));
            groupBy.Message.ShouldContain("GetSugarQueryableAsync()");

            var join = Should.Throw<NotSupportedException>(() =>
                query.Join(query, outer => outer.Id, inner => inner.Id, (outer, inner) => outer)
            );
            join.Message.ShouldContain("GetSugarQueryableAsync()");
        });
    }

    [Fact]
    public async Task Linq_Query_Should_Honor_Soft_Delete_Filter_Switches()
    {
        var deleted = new TestEntity { Name = "deleted", Quantity = 99 };
        var retained = new TestEntity { Name = "retained", Quantity = 1 };

        await WithUnitOfWorkAsync(async () =>
        {
            await _repository.InsertManyAsync(new[] { deleted, retained });
            await _repository.DeleteAsync(deleted);
        });

        await WithUnitOfWorkAsync(async () =>
        {
            var query = await _repository.GetQueryableAsync();
            query.Select(x => x.Name).ToList().ShouldBe(new[] { "retained" });

            using (GetRequiredService<IDataFilter>().Disable<ISoftDelete>())
            {
                query = await _repository.GetQueryableAsync();
                query.Count().ShouldBe(2);
                query.Single(x => x.Id == deleted.Id).IsDeleted.ShouldBeTrue();
                (await _asyncProvider.CountAsync(query)).ShouldBe(2);
            }

            query.Count().ShouldBe(1);
        });
    }

    private async Task SeedAsync()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            await _repository.InsertManyAsync(
                new[]
                {
                    new TestEntity { Name = "alpha", Quantity = 2 },
                    new TestEntity { Name = "beta", Quantity = 2 },
                    new TestEntity { Name = "gamma", Quantity = 1 },
                    new TestEntity { Name = "delta", Quantity = 4 },
                    new TestEntity { Name = "epsilon", Quantity = 3 },
                }
            );
        });
    }
}
