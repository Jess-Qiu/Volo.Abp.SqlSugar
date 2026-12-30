using System.Linq;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Entities.Events;
using Volo.Abp.Uow;

namespace Volo.Abp.Domain.Repositories.SqlSugar;

/// <summary>
/// Collects entity-change events and aggregate domain events after SqlSugar writes.
/// </summary>
public interface ISqlSugarDomainEventCollector
{
    /// <summary>
    /// Collects events for an inserted entity.
    /// </summary>
    void OnCreated(object entity);

    /// <summary>
    /// Collects events for an updated entity.
    /// </summary>
    void OnUpdated(object entity);

    /// <summary>
    /// Collects events for a deleted entity.
    /// </summary>
    void OnDeleted(object entity);
}

/// <inheritdoc />
public class SqlSugarDomainEventCollector : ISqlSugarDomainEventCollector, ITransientDependency
{
    /// <summary>
    /// Gets the unit of work manager.
    /// </summary>
    protected IUnitOfWorkManager UnitOfWorkManager { get; }

    /// <summary>
    /// Gets the ABP entity-change event helper.
    /// </summary>
    protected IEntityChangeEventHelper EntityChangeEventHelper { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="SqlSugarDomainEventCollector"/> class.
    /// </summary>
    public SqlSugarDomainEventCollector(
        IUnitOfWorkManager unitOfWorkManager,
        IEntityChangeEventHelper entityChangeEventHelper
    )
    {
        UnitOfWorkManager = unitOfWorkManager;
        EntityChangeEventHelper = entityChangeEventHelper;
    }

    /// <inheritdoc />
    public virtual void OnCreated(object entity)
    {
        EntityChangeEventHelper.PublishEntityCreatedEvent(entity);
        CollectAggregateEvents(entity);
    }

    /// <inheritdoc />
    public virtual void OnUpdated(object entity)
    {
        if (entity is ISoftDelete softDelete && softDelete.IsDeleted)
        {
            EntityChangeEventHelper.PublishEntityDeletedEvent(entity);
        }
        else
        {
            EntityChangeEventHelper.PublishEntityUpdatedEvent(entity);
        }

        CollectAggregateEvents(entity);
    }

    /// <inheritdoc />
    public virtual void OnDeleted(object entity)
    {
        EntityChangeEventHelper.PublishEntityDeletedEvent(entity);
        CollectAggregateEvents(entity);
    }

    /// <summary>
    /// Moves aggregate events to the current unit of work and clears the aggregate buffers.
    /// </summary>
    protected virtual void CollectAggregateEvents(object entity)
    {
        if (entity is not IGeneratesDomainEvents source)
        {
            return;
        }

        var unitOfWork = UnitOfWorkManager.Current;

        var localEvents = source.GetLocalEvents()?.ToArray();
        if (localEvents != null && localEvents.Length > 0)
        {
            foreach (var eventRecord in localEvents)
            {
                unitOfWork?.AddOrReplaceLocalEvent(
                    new UnitOfWorkEventRecord(
                        eventRecord.EventData.GetType(),
                        eventRecord.EventData,
                        eventRecord.EventOrder
                    )
                );
            }

            source.ClearLocalEvents();
        }

        var distributedEvents = source.GetDistributedEvents()?.ToArray();
        if (distributedEvents != null && distributedEvents.Length > 0)
        {
            foreach (var eventRecord in distributedEvents)
            {
                unitOfWork?.AddOrReplaceDistributedEvent(
                    new UnitOfWorkEventRecord(
                        eventRecord.EventData.GetType(),
                        eventRecord.EventData,
                        eventRecord.EventOrder
                    )
                );
            }

            source.ClearDistributedEvents();
        }
    }
}
