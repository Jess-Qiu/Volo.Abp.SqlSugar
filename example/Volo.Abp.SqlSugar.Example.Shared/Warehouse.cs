using System;
using System.Collections.Generic;
using SqlSugar;
using Volo.Abp.Auditing;
using Volo.Abp.Domain.Entities;
using Volo.Abp.MultiTenancy;
using Volo.Abp.Uow;

namespace Volo.Abp.SqlSugar.Example.Shared;

/// <summary>
/// 仓库聚合根：多租户 + 软删除 + 全审计 + 并发戳 + 实体版本 + 领域事件。
/// 两个 Web 示例（Basic / Full）共用。
/// </summary>
/// <remarks>
/// 直接实现 ABP 接口而非继承 ABP 实体基类，由仓储层识别接口并自动处理租户过滤、软删除、审计字段、并发戳与实体版本递增；
/// 本地与分布式领域事件暂存在实体内部集合中，随工作单元提交由 ABP 统一分发。
/// </remarks>
[SugarTable("Warehouses")]
public class Warehouse
    : IAggregateRoot<Guid>,
        IGeneratesDomainEvents,
        IFullAuditedObject,
        IMultiTenant,
        IHasConcurrencyStamp,
        IHasEntityVersion
{
    private readonly List<DomainEventRecord> _localEvents = new();
    private readonly List<DomainEventRecord> _distributedEvents = new();

    /// <summary>
    /// 仓库主键，由 <c>[SugarColumn(IsPrimaryKey = true)]</c> 指定为主键列。
    /// </summary>
    [SugarColumn(IsPrimaryKey = true)]
    public Guid Id { get; set; }

    /// <summary>
    /// 仓库编码。
    /// </summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>
    /// 仓库名称。
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 所属租户 ID；必须映射为可空列（<c>IsNullable = true</c>），否则宿主插入数据时数据库非空约束会失败。
    /// </summary>
    /// <value>当前所属租户的 ID；<c>null</c> 表示宿主（Host）侧数据。</value>
    [SugarColumn(IsNullable = true)]
    public Guid? TenantId { get; set; }

    /// <summary>
    /// 软删除标记；默认查询由仓储过滤器自动排除已删除行。
    /// </summary>
    public bool IsDeleted { get; set; }

    /// <summary>
    /// 执行软删除的用户 ID（删除审计字段）。
    /// </summary>
    [SugarColumn(IsNullable = true)]
    public Guid? DeleterId { get; set; }

    /// <summary>
    /// 软删除发生时间（删除审计字段）。
    /// </summary>
    [SugarColumn(IsNullable = true)]
    public DateTime? DeletionTime { get; set; }

    /// <summary>
    /// 创建时间，由 ABP 审计属性设置器在插入时自动填充。
    /// </summary>
    public DateTime CreationTime { get; set; }

    /// <summary>
    /// 创建者用户 ID（创建审计字段，可空）。
    /// </summary>
    [SugarColumn(IsNullable = true)]
    public Guid? CreatorId { get; set; }

    /// <summary>
    /// 最后修改时间（修改审计字段，可空）。
    /// </summary>
    [SugarColumn(IsNullable = true)]
    public DateTime? LastModificationTime { get; set; }

    /// <summary>
    /// 最后修改者用户 ID（修改审计字段，可空）。
    /// </summary>
    [SugarColumn(IsNullable = true)]
    public Guid? LastModifierId { get; set; }

    /// <summary>
    /// 乐观并发戳（长度 40）；仓储更新时以原并发戳限定 UPDATE 条件，并写入新的 GUID 字符串。
    /// </summary>
    [SugarColumn(Length = 40)]
    public string ConcurrencyStamp { get; set; } = string.Empty;

    /// <summary>
    /// 实体版本号，由仓储在更新时通过 ABP 审计属性设置器递增。
    /// </summary>
    public int EntityVersion { get; set; }

    /// <summary>
    /// 初始化仓库实例，并按当前租户上下文初始化租户 ID。
    /// </summary>
    public Warehouse()
    {
        // 与 ABP Entity 基类构造函数行为一致：从当前 ICurrentTenant 上下文写入 TenantId（宿主下为 null）。
        EntityHelper.TrySetTenantId(this);
    }

    /// <summary>
    /// 创建仓库工厂方法，封装初始编码与名称赋值。
    /// </summary>
    /// <param name="code">仓库编码。</param>
    /// <param name="name">仓库名称。</param>
    /// <returns>新建的 <see cref="Warehouse"/> 实例（尚未写入数据库，主键与初始并发戳由仓储插入时补齐）。</returns>
    public static Warehouse Create(string code, string name)
    {
        return new Warehouse { Code = code, Name = name };
    }

    /// <summary>
    /// 修改仓库名称并登记本地领域事件。
    /// </summary>
    /// <param name="name">新的仓库名称。</param>
    public void Rename(string name)
    {
        Name = name;
        AddLocalEvent(new WarehouseRenamedEvent(Id, name));
    }

    /// <summary>
    /// 显式登记仓库已创建的本地领域事件（供创建流程在赋值完成后调用）。
    /// </summary>
    public void MarkCreatedEvent()
    {
        AddLocalEvent(new WarehouseCreatedEvent(Id, Code, Name));
    }

    /// <summary>
    /// 向实体添加一条本地领域事件。
    /// </summary>
    /// <param name="eventData">领域事件数据对象。</param>
    public void AddLocalEvent(object eventData)
    {
        // EventOrderGenerator.GetNext() 生成递增序号，保证同一工作单元内按登记顺序分发事件。
        _localEvents.Add(new DomainEventRecord(eventData, EventOrderGenerator.GetNext()));
    }

    /// <summary>
    /// 向实体添加一条分布式领域事件。
    /// </summary>
    /// <param name="eventData">分布式事件数据对象。</param>
    public void AddDistributedEvent(object eventData)
    {
        _distributedEvents.Add(new DomainEventRecord(eventData, EventOrderGenerator.GetNext()));
    }

    /// <summary>
    /// 获取当前积累的本地领域事件。
    /// </summary>
    /// <returns>本地领域事件记录序列。</returns>
    public IEnumerable<DomainEventRecord> GetLocalEvents() => _localEvents;

    /// <summary>
    /// 获取当前积累的分布式领域事件。
    /// </summary>
    /// <returns>分布式领域事件记录序列。</returns>
    public IEnumerable<DomainEventRecord> GetDistributedEvents() => _distributedEvents;

    /// <summary>
    /// 清空已分发的本地领域事件集合。
    /// </summary>
    public void ClearLocalEvents() => _localEvents.Clear();

    /// <summary>
    /// 清空已分发的分布式领域事件集合。
    /// </summary>
    public void ClearDistributedEvents() => _distributedEvents.Clear();

    /// <summary>
    /// 获取实体主键数组（实现 ABP <c>IEntity</c> 接口约定）。
    /// </summary>
    /// <returns>包含 <see cref="Id"/> 的单元素数组。</returns>
    public object?[] GetKeys() => new object?[] { Id };

    /// <summary>
    /// 获取字符串形式的主键，供 ABP 审计与事件日志标识实体。
    /// </summary>
    /// <returns>主键的字符串表示。</returns>
    public string? GetObjectKey() => Id.ToString();
}

/// <summary>
/// 仓库创建本地领域事件。
/// </summary>
/// <param name="WarehouseId">仓库主键 ID。</param>
/// <param name="Code">仓库编码。</param>
/// <param name="Name">仓库名称。</param>
public record WarehouseCreatedEvent(Guid WarehouseId, string Code, string Name);

/// <summary>
/// 仓库更名本地领域事件。
/// </summary>
/// <param name="WarehouseId">仓库主键 ID。</param>
/// <param name="NewName">新的仓库名称。</param>
public record WarehouseRenamedEvent(Guid WarehouseId, string NewName);
