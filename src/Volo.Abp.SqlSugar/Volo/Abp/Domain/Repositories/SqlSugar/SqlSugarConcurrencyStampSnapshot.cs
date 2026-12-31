using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Uow;

namespace Volo.Abp.Domain.Repositories.SqlSugar;

/// <summary>
/// 存储当前工作单元（UOW）内已物化实体原始并发戳的快照，为乐观并发更新提供比较基准。
/// </summary>
/// <remarks>
/// 本类为单例，快照数据按 UOW 隔离存放；SqlSugar 更新会将新并发戳写回实体属性，仅凭实体当前属性无法还原加载时的旧并发戳，因此需在物化时单独留存。
/// </remarks>
public class SqlSugarConcurrencyStampSnapshot : ISingletonDependency
{
    /// <summary>
    /// 快照表在 UOW <c>Items</c> 字典中的存储键名。
    /// </summary>
    public const string UnitOfWorkItemKey = "Volo.Abp.SqlSugar.ConcurrencyStampSnapshots";

    /// <summary>
    /// 获取工作单元管理器。
    /// </summary>
    protected IUnitOfWorkManager UnitOfWorkManager { get; }

    /// <summary>
    /// 初始化 <see cref="SqlSugarConcurrencyStampSnapshot" /> 类的新实例。
    /// </summary>
    /// <param name="unitOfWorkManager">工作单元管理器。</param>
    public SqlSugarConcurrencyStampSnapshot(IUnitOfWorkManager unitOfWorkManager)
    {
        UnitOfWorkManager = unitOfWorkManager;
    }

    /// <summary>
    /// 记录实体在当前 UOW 中首次观察到的并发戳快照，已存在快照时不覆盖。
    /// </summary>
    /// <param name="entity">要记录并发戳的实体；未实现 <see cref="IHasConcurrencyStamp" /> 或当前无活动 UOW 时忽略。</param>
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

        // 快照挂在 UOW.Items 下随 UOW 结束释放；使用 ConditionalWeakTable 以实体引用为弱键，避免强引用阻止实体回收。
        var snapshots =
            (ConditionalWeakTable<IEntity, string>)
                unitOfWork.Items.GetOrAdd(
                    UnitOfWorkItemKey,
                    () => new ConditionalWeakTable<IEntity, string>()
                );

        // 仅保留首次物化时的并发戳，防止同一 UOW 内重复查询同一实例时覆盖尚未消费的原始基准。
        if (!snapshots.TryGetValue(entity, out _))
        {
            snapshots.Add(entity, stamped.ConcurrencyStamp);
        }
    }

    /// <summary>
    /// 取出并移除实体的原始并发戳快照；无快照时返回实体当前的并发戳。
    /// </summary>
    /// <param name="entity">要获取并发戳的实体。</param>
    /// <returns>用于更新 WHERE 条件的原始并发戳；未实现并发戳接口的实体返回空字符串。</returns>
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
            // 取出后立即移除：首次更新成功后数据库并发戳已更新为新值，同一 UOW 内再次更新应回退到实体当前并发戳。
            snapshots.Remove(entity);
            return originalStamp;
        }

        return stamped.ConcurrencyStamp;
    }
}
