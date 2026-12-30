using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Shouldly;
using Volo.Abp.Domain.Entities.Events;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.EventBus.Local;
using Volo.Abp.Uow;
using Xunit;

namespace Volo.Abp.SqlSugar.DomainEvents;

public class SqlSugarDomainEvents_Tests : SqlSugarTestBase
{
    private readonly IRepository<TestEntity, Guid> _repository;
    private readonly ILocalEventBus _localEventBus;
    private readonly IUnitOfWorkManager _unitOfWorkManager;

    public SqlSugarDomainEvents_Tests()
    {
        _repository = GetRequiredService<IRepository<TestEntity, Guid>>();
        _localEventBus = GetRequiredService<ILocalEventBus>();
        _unitOfWorkManager = GetRequiredService<IUnitOfWorkManager>();
    }

    [Fact]
    public async Task Entity_Change_Events_Should_Publish_Once_On_UnitOfWork_Complete()
    {
        var created = new List<EntityCreatedEventData<TestEntity>>();
        var updated = new List<EntityUpdatedEventData<TestEntity>>();
        var deleted = new List<EntityDeletedEventData<TestEntity>>();

        using var createdSubscription = _localEventBus.Subscribe<
            EntityCreatedEventData<TestEntity>
        >(eventData =>
        {
            created.Add(eventData);
            return Task.CompletedTask;
        });
        using var updatedSubscription = _localEventBus.Subscribe<
            EntityUpdatedEventData<TestEntity>
        >(eventData =>
        {
            updated.Add(eventData);
            return Task.CompletedTask;
        });
        using var deletedSubscription = _localEventBus.Subscribe<
            EntityDeletedEventData<TestEntity>
        >(eventData =>
        {
            deleted.Add(eventData);
            return Task.CompletedTask;
        });

        var entity = new TestEntity { Name = "before", Quantity = 1 };
        using (var uow = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true))
        {
            await _repository.InsertAsync(entity);
            entity.Name = "after";
            await _repository.UpdateAsync(entity);
            await _repository.DeleteAsync(entity);

            created.ShouldBeEmpty();
            updated.ShouldBeEmpty();
            deleted.ShouldBeEmpty();

            await uow.CompleteAsync();

            created.Count.ShouldBe(1);
            updated.Count.ShouldBe(1);
            deleted.Count.ShouldBe(1);
            created.Single().Entity.ShouldBeSameAs(entity);
            updated.Single().Entity.ShouldBeSameAs(entity);
            deleted.Single().Entity.ShouldBeSameAs(entity);
        }
    }

    [Fact]
    public async Task Multiple_Updates_Of_The_Same_Entity_Should_Publish_One_Update_Event()
    {
        var updatedCount = 0;
        using var subscription = _localEventBus.Subscribe<EntityUpdatedEventData<TestEntity>>(
            eventData =>
            {
                updatedCount++;
                eventData.Entity.Name.ShouldBe("second");
                return Task.CompletedTask;
            }
        );

        using (var uow = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true))
        {
            var entity = new TestEntity { Name = "initial", Quantity = 1 };
            await _repository.InsertAsync(entity);

            entity.Name = "first";
            await _repository.UpdateAsync(entity);
            entity.Name = "second";
            await _repository.UpdateAsync(entity);

            updatedCount.ShouldBe(0);
            await uow.CompleteAsync();
            updatedCount.ShouldBe(1);
        }
    }

    [Fact]
    public async Task Aggregate_Local_Events_Should_Be_Collected_Cleared_And_Not_Duplicated()
    {
        var received = new List<SqlSugarTestLocalEvent>();
        using var subscription = _localEventBus.Subscribe<SqlSugarTestLocalEvent>(eventData =>
        {
            received.Add(eventData);
            return Task.CompletedTask;
        });

        var entity = new TestEntity { Name = "aggregate", Quantity = 1 };
        using (var uow = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true))
        {
            entity.AddLocalEvent(new SqlSugarTestLocalEvent("insert"));
            await _repository.InsertAsync(entity);
            entity.GetLocalEvents().ShouldBeEmpty();

            entity.AddLocalEvent(new SqlSugarTestLocalEvent("update"));
            entity.Name = "updated-1";
            await _repository.UpdateAsync(entity);
            entity.GetLocalEvents().ShouldBeEmpty();

            entity.Name = "updated-2";
            await _repository.UpdateAsync(entity);
            entity.GetLocalEvents().ShouldBeEmpty();

            received.ShouldBeEmpty();
            await uow.CompleteAsync();

            received.Select(x => x.Message).ShouldBe(new[] { "insert", "update" });
        }
    }

    [Fact]
    public async Task Rolling_Back_A_UnitOfWork_Should_Not_Publish_Events()
    {
        var createdCount = 0;
        var domainEventCount = 0;
        using var createdSubscription = _localEventBus.Subscribe<
            EntityCreatedEventData<TestEntity>
        >(_ =>
        {
            createdCount++;
            return Task.CompletedTask;
        });
        using var domainSubscription = _localEventBus.Subscribe<SqlSugarTestLocalEvent>(_ =>
        {
            domainEventCount++;
            return Task.CompletedTask;
        });

        var entity = new TestEntity { Name = "rolled-back", Quantity = 1 };
        using (_unitOfWorkManager.Begin(requiresNew: true, isTransactional: true))
        {
            entity.AddLocalEvent(new SqlSugarTestLocalEvent("rolled-back"));
            await _repository.InsertAsync(entity);
            // Do not call CompleteAsync: Dispose rolls back and discards queued events.
        }

        createdCount.ShouldBe(0);
        domainEventCount.ShouldBe(0);

        using var client = CreateIndependentClient();
        (await client.Queryable<TestEntity>().Where(x => x.Id == entity.Id).CountAsync()).ShouldBe(
            0
        );
    }
}

public sealed record SqlSugarTestLocalEvent(string Message);
