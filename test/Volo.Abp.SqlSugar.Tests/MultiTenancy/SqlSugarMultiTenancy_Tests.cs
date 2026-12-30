using System;
using System.Threading.Tasks;
using Shouldly;
using Volo.Abp.Data;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.MultiTenancy;
using Xunit;

namespace Volo.Abp.SqlSugar.MultiTenancy;

public class SqlSugarMultiTenancy_Tests : SqlSugarTestBase
{
    private readonly IRepository<TestEntity, Guid> _repository;
    private readonly IRepository<SecondTestEntity, Guid> _secondRepository;
    private readonly ICurrentTenant _currentTenant;
    private readonly IDataFilter _dataFilter;

    public SqlSugarMultiTenancy_Tests()
    {
        _repository = GetRequiredService<IRepository<TestEntity, Guid>>();
        _secondRepository = GetRequiredService<IRepository<SecondTestEntity, Guid>>();
        _currentTenant = GetRequiredService<ICurrentTenant>();
        _dataFilter = GetRequiredService<IDataFilter>();
    }

    [Fact]
    public async Task Tenant_And_Host_Data_Should_Be_Isolated()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var hostEntity = new TestEntity { Name = "host" };
        TestEntity tenantAEntity;

        await WithUnitOfWorkAsync(async () => await _repository.InsertAsync(hostEntity));

        using (_currentTenant.Change(tenantA))
        {
            tenantAEntity = new TestEntity { Name = "tenant-a" };
            await WithUnitOfWorkAsync(async () => await _repository.InsertAsync(tenantAEntity));
            tenantAEntity.TenantId.ShouldBe(tenantA);
        }

        using (_currentTenant.Change(tenantB))
        {
            await WithUnitOfWorkAsync(async () =>
            {
                (await _repository.GetListAsync()).ShouldBeEmpty();
                (await _repository.FindAsync(tenantAEntity.Id)).ShouldBeNull();
            });
        }

        _currentTenant.Id.ShouldBeNull();
        await WithUnitOfWorkAsync(async () =>
        {
            var hostRows = await _repository.GetListAsync();
            hostRows.Count.ShouldBe(1);
            hostRows[0].Id.ShouldBe(hostEntity.Id);
            hostRows[0].TenantId.ShouldBeNull();
        });
    }

    [Fact]
    public async Task Disabling_MultiTenant_Filter_Should_Query_Across_Tenants()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();

        await WithUnitOfWorkAsync(async () =>
            await _repository.InsertAsync(new TestEntity { Name = "host" })
        );

        using (_currentTenant.Change(tenantA))
        {
            await WithUnitOfWorkAsync(async () =>
                await _repository.InsertAsync(new TestEntity { Name = "tenant-a" })
            );
        }

        using (_currentTenant.Change(tenantB))
        {
            await WithUnitOfWorkAsync(async () =>
            {
                (await _repository.GetCountAsync()).ShouldBe(0);

                using (_dataFilter.Disable<IMultiTenant>())
                {
                    (await _repository.GetCountAsync()).ShouldBe(2);
                }

                (await _repository.GetCountAsync()).ShouldBe(0);
            });
        }
    }

    [Fact]
    public async Task Non_MultiTenant_Entity_Should_Be_Readable_And_Writable_In_Tenant_Context()
    {
        var entity = new SecondTestEntity { Name = "global" };

        using (_currentTenant.Change(Guid.NewGuid()))
        {
            await WithUnitOfWorkAsync(async () =>
            {
                await _secondRepository.InsertAsync(entity);
                (await _secondRepository.GetAsync(entity.Id)).Name.ShouldBe("global");
            });
        }

        using var client = CreateIndependentClient();
        (
            await client.Queryable<SecondTestEntity>().Where(x => x.Id == entity.Id).CountAsync()
        ).ShouldBe(1);
    }
}
