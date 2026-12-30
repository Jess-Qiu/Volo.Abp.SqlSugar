using System;
using System.Collections.Generic;
using SqlSugar;
using Volo.Abp.Auditing;
using Volo.Abp.Domain.Entities;
using Volo.Abp.MultiTenancy;
using Volo.Abp.Uow;

namespace Volo.Abp.SqlSugar.Example;

/// <summary>
/// 仓库聚合根：多租户 + 软删除 + 全审计 + 并发戳 + 实体版本 + 领域事件。
/// </summary>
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

    [SugarColumn(IsPrimaryKey = true)]
    public Guid Id { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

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

    public static Warehouse Create(string code, string name)
    {
        return new Warehouse { Code = code, Name = name };
    }

    public Warehouse()
    {
        // 与 ABP Entity 基类构造函数行为一致：按当前 ICurrentTenant 自动写入 TenantId。
        EntityHelper.TrySetTenantId(this);
    }

    public void Rename(string name)
    {
        Name = name;
        AddLocalEvent(new WarehouseRenamedEvent(Id, name));
    }

    public void MarkCreatedEvent()
    {
        AddLocalEvent(new WarehouseCreatedEvent(Id, Code, Name));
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

    public object?[] GetKeys() => new object?[] { Id };

    public string? GetObjectKey() => Id.ToString();
}

/// <summary>示例本地领域事件：仓库创建。</summary>
public record WarehouseCreatedEvent(Guid WarehouseId, string Code, string Name);

/// <summary>示例本地领域事件：仓库更名。</summary>
public record WarehouseRenamedEvent(Guid WarehouseId, string NewName);
