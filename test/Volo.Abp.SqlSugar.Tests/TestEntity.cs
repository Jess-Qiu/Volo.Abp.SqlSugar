using System;
using System.Collections.Generic;
using SqlSugar;
using Volo.Abp.Auditing;
using Volo.Abp.Domain.Entities;
using Volo.Abp.MultiTenancy;
using Volo.Abp.Uow;

namespace Volo.Abp.SqlSugar;

/// <summary>
/// 覆盖 ABP 横切概念的测试聚合根：多租户、软删除、全审计、并发戳、实体版本与领域事件。
/// 直接实现 ABP 接口而不是继承 ABP 实体基类，符合 SqlSugar 实体需要公共 setter 的映射习惯。
/// </summary>
[SugarTable("TestEntities")]
public class TestEntity
    : IAggregateRoot<Guid>,
        IGeneratesDomainEvents,
        IFullAuditedObject,
        IMultiTenant,
        IHasConcurrencyStamp,
        IHasEntityVersion
{
    private readonly List<DomainEventRecord> _localEvents = new();
    private readonly List<DomainEventRecord> _distributedEvents = new();

    [SugarColumn(IsPrimaryKey = true)]
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Quantity { get; set; }

    [SugarColumn(IsNullable = true)]
    public Guid? TenantId { get; set; }

    public bool IsDeleted { get; set; }

    [SugarColumn(IsNullable = true)]
    public Guid? DeleterId { get; set; }

    [SugarColumn(IsNullable = true)]
    public DateTime? DeletionTime { get; set; }

    public DateTime CreationTime { get; set; }

    [SugarColumn(IsNullable = true)]
    public Guid? CreatorId { get; set; }

    [SugarColumn(IsNullable = true)]
    public DateTime? LastModificationTime { get; set; }

    [SugarColumn(IsNullable = true)]
    public Guid? LastModifierId { get; set; }

    [SugarColumn(Length = 40)]
    public string ConcurrencyStamp { get; set; } = string.Empty;

    public int EntityVersion { get; set; }

    public TestEntity()
    {
        // Match ABP's Entity base constructor when this POCO implements the interfaces directly.
        EntityHelper.TrySetTenantId(this);
    }

    public object?[] GetKeys()
    {
        return new object?[] { Id };
    }

    public string? GetObjectKey()
    {
        return Id.ToString();
    }

    public void AddLocalEvent(object eventData)
    {
        _localEvents.Add(new DomainEventRecord(eventData, EventOrderGenerator.GetNext()));
    }

    public void AddDistributedEvent(object eventData)
    {
        _distributedEvents.Add(new DomainEventRecord(eventData, EventOrderGenerator.GetNext()));
    }

    public IEnumerable<DomainEventRecord> GetLocalEvents() => _localEvents;

    public IEnumerable<DomainEventRecord> GetDistributedEvents() => _distributedEvents;

    public void ClearLocalEvents() => _localEvents.Clear();

    public void ClearDistributedEvents() => _distributedEvents.Clear();
}
