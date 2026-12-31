using System.Linq;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Entities.Events;
using Volo.Abp.Uow;

namespace Volo.Abp.Domain.Repositories.SqlSugar;

/// <summary>
/// 在 SqlSugar 写操作执行后，收集实体变更事件与聚合根领域事件。
/// </summary>
public interface ISqlSugarDomainEventCollector
{
    /// <summary>
    /// 收集实体新增对应的事件。
    /// </summary>
    /// <param name="entity">新增的实体。</param>
    void OnCreated(object entity);

    /// <summary>
    /// 收集实体更新对应的事件；若实体已处于软删除状态，则按删除事件处理。
    /// </summary>
    /// <param name="entity">更新的实体。</param>
    void OnUpdated(object entity);

    /// <summary>
    /// 收集实体删除对应的事件。
    /// </summary>
    /// <param name="entity">删除的实体。</param>
    void OnDeleted(object entity);
}

/// <summary>
/// 默认的 SqlSugar 领域事件收集器，将实体变更事件交由 ABP 辅助器处理，并将聚合根事件移交当前 UOW 统一在提交前发布。
/// </summary>
/// <remarks>
/// 本收集器不对实体变更事件做自行去重，事件分发与合并由 ABP 事件管线和 UOW 事件缓冲负责；事务回滚时 UOW 中暂存的事件不会发布。
/// </remarks>
public class SqlSugarDomainEventCollector : ISqlSugarDomainEventCollector, ITransientDependency
{
    /// <summary>
    /// 获取工作单元管理器。
    /// </summary>
    protected IUnitOfWorkManager UnitOfWorkManager { get; }

    /// <summary>
    /// 获取 ABP 实体变更事件辅助器。
    /// </summary>
    protected IEntityChangeEventHelper EntityChangeEventHelper { get; }

    /// <summary>
    /// 初始化 <see cref="SqlSugarDomainEventCollector" /> 类的新实例。
    /// </summary>
    /// <param name="unitOfWorkManager">工作单元管理器。</param>
    /// <param name="entityChangeEventHelper">ABP 实体变更事件辅助器。</param>
    public SqlSugarDomainEventCollector(
        IUnitOfWorkManager unitOfWorkManager,
        IEntityChangeEventHelper entityChangeEventHelper
    )
    {
        UnitOfWorkManager = unitOfWorkManager;
        EntityChangeEventHelper = entityChangeEventHelper;
    }

    /// <summary>
    /// 发布实体创建事件并收集聚合根领域事件。
    /// </summary>
    /// <param name="entity">新增的实体。</param>
    public virtual void OnCreated(object entity)
    {
        EntityChangeEventHelper.PublishEntityCreatedEvent(entity);
        CollectAggregateEvents(entity);
    }

    /// <summary>
    /// 发布实体更新事件并收集聚合根领域事件；若实体已软删除（<see cref="ISoftDelete.IsDeleted" /> 为 <c>true</c>），改发实体删除事件。
    /// </summary>
    /// <param name="entity">更新的实体。</param>
    public virtual void OnUpdated(object entity)
    {
        // UpdateAsync 可能用于写入已标记软删除的实体，业务语义上是删除而非普通修改。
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

    /// <summary>
    /// 发布实体删除事件并收集聚合根领域事件。
    /// </summary>
    /// <param name="entity">删除的实体。</param>
    public virtual void OnDeleted(object entity)
    {
        EntityChangeEventHelper.PublishEntityDeletedEvent(entity);
        CollectAggregateEvents(entity);
    }

    /// <summary>
    /// 将聚合根缓存的本地与分布式领域事件转存到当前 UOW，并清空聚合根上的事件缓冲区。
    /// </summary>
    /// <param name="entity">可能实现了 <see cref="IGeneratesDomainEvents" /> 的实体。</param>
    /// <remarks>事件先暂存在 UOW 中，仅在 UOW 事务提交成功后由 ABP 统一发布；若事务回滚，这些事件随 UOW 丢弃而不会发出。</remarks>
    protected virtual void CollectAggregateEvents(object entity)
    {
        if (entity is not IGeneratesDomainEvents source)
        {
            return;
        }

        var unitOfWork = UnitOfWorkManager.Current;

        // 先快照为数组再遍历，避免转存过程中源集合发生变化；保留原事件类型、数据与顺序。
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

            // 转存后清空本地缓冲区，避免聚合根后续再次写入时重复收集同一批事件。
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

            // 分布式事件同样只移交 UOW 暂存并清空聚合根缓冲，避免回滚后已发出消息而数据库未提交的不一致。
            source.ClearDistributedEvents();
        }
    }
}
