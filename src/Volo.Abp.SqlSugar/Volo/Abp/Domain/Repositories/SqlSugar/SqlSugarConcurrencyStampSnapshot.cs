using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Uow;

namespace Volo.Abp.Domain.Repositories.SqlSugar;

/// <summary>
/// Stores original concurrency stamps for entities materialized in the current unit of work.
/// </summary>
public class SqlSugarConcurrencyStampSnapshot : ISingletonDependency
{
    /// <summary>
    /// The unit-of-work item key used for the weak entity snapshot table.
    /// </summary>
    public const string UnitOfWorkItemKey = "Volo.Abp.SqlSugar.ConcurrencyStampSnapshots";

    /// <summary>
    /// Gets the unit of work manager.
    /// </summary>
    protected IUnitOfWorkManager UnitOfWorkManager { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="SqlSugarConcurrencyStampSnapshot"/> class.
    /// </summary>
    public SqlSugarConcurrencyStampSnapshot(IUnitOfWorkManager unitOfWorkManager)
    {
        UnitOfWorkManager = unitOfWorkManager;
    }

    /// <summary>
    /// Remembers the first concurrency stamp observed for an entity in this unit of work.
    /// </summary>
    public virtual void Remember(IEntity entity)
    {
        if (entity is not IHasConcurrencyStamp stamped)
        {
            return;
        }

        var unitOfWork = UnitOfWorkManager.Current;
        if (unitOfWork == null)
        {
            return;
        }

        var snapshots =
            (ConditionalWeakTable<IEntity, string>)
                unitOfWork.Items.GetOrAdd(
                    UnitOfWorkItemKey,
                    () => new ConditionalWeakTable<IEntity, string>()
                );

        if (!snapshots.TryGetValue(entity, out _))
        {
            snapshots.Add(entity, stamped.ConcurrencyStamp);
        }
    }

    /// <summary>
    /// Takes the remembered stamp, or returns the entity's current stamp when no snapshot exists.
    /// </summary>
    public virtual string TakeOrCurrent(IEntity entity)
    {
        if (entity is not IHasConcurrencyStamp stamped)
        {
            return string.Empty;
        }

        var unitOfWork = UnitOfWorkManager.Current;
        if (
            unitOfWork == null
            || unitOfWork.Items.GetOrDefault(UnitOfWorkItemKey)
                is not ConditionalWeakTable<IEntity, string> snapshots
        )
        {
            return stamped.ConcurrencyStamp;
        }

        if (snapshots.TryGetValue(entity, out var originalStamp))
        {
            snapshots.Remove(entity);
            return originalStamp;
        }

        return stamped.ConcurrencyStamp;
    }
}
