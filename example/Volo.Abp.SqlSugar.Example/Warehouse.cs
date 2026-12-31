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
/// <remarks>
/// 通过 <c>IAggregateRoot&lt;Guid&gt;</c> 实现 <c>IEntity&lt;Guid&gt;</c> 契约，并通过各标记接口让 ABP 仓储识别软删除、多租户、审计与并发能力。
/// SqlSugar 侧使用 <c>SugarTable</c> 指定表名、<c>SugarColumn</c> 配置列映射，不使用 SqlSugar 自带的 ITenant 或逻辑删除标记，避免与 ABP 语义叠加。
/// 所有可空属性均显式标注 <c>[SugarColumn(IsNullable = true)]</c>，防止 CodeFirst 建表生成 NOT NULL 列导致宿主或新建数据写入失败。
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
    // 领域事件先缓存在聚合根内部列表中，仓储写入成功后移交当前 UOW 并清空，事务提交时才发布。
    private readonly List<DomainEventRecord> _localEvents = new();
    private readonly List<DomainEventRecord> _distributedEvents = new();

    /// <summary>
    /// 实体主键，满足 <c>IEntity&lt;Guid&gt;</c> 契约，由仓储插入时自动生成 Guid。
    /// </summary>
    [SugarColumn(IsPrimaryKey = true)]
    public Guid Id { get; set; }

    /// <summary>
    /// 仓库业务编码。
    /// </summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>
    /// 仓库名称。
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 所属租户 ID；为 <c>null</c> 表示宿主侧数据。
    /// </summary>
    /// <remarks>
    /// 必须保持列可空（<c>IsNullable = true</c>）：宿主上下文的 TenantId 为 <c>null</c>，若 CodeFirst 建成 NOT NULL 列，宿主插入会直接失败。
    /// </remarks>
    [SugarColumn(IsNullable = true)]
    public Guid? TenantId { get; set; }

    /// <summary>
    /// 是否已软删除；仓储查询默认只返回 <c>false</c> 的记录。
    /// </summary>
    public bool IsDeleted { get; set; }

    /// <summary>
    /// 执行软删除的用户 ID；未删除或宿主删除审计中可为 <c>null</c>。
    /// </summary>
    [SugarColumn(IsNullable = true)]
    public Guid? DeleterId { get; set; }

    /// <summary>
    /// 软删除时间；未删除时为 <c>null</c>。
    /// </summary>
    [SugarColumn(IsNullable = true)]
    public DateTime? DeletionTime { get; set; }

    /// <summary>
    /// 创建时间，由仓储插入前自动写入。
    /// </summary>
    public DateTime CreationTime { get; set; }

    /// <summary>
    /// 创建人用户 ID，未登录宿主场景下可为 <c>null</c>。
    /// </summary>
    [SugarColumn(IsNullable = true)]
    public Guid? CreatorId { get; set; }

    /// <summary>
    /// 最后修改时间，首次更新后由仓储写入。
    /// </summary>
    [SugarColumn(IsNullable = true)]
    public DateTime? LastModificationTime { get; set; }

    /// <summary>
    /// 最后修改人用户 ID，首次更新且存在当前用户时写入。
    /// </summary>
    [SugarColumn(IsNullable = true)]
    public Guid? LastModifierId { get; set; }

    /// <summary>
    /// 乐观并发戳，更新时由仓储刷新并作为 UPDATE 的 WHERE 比较条件。
    /// </summary>
    [SugarColumn(Length = 40)]
    public string ConcurrencyStamp { get; set; } = string.Empty;

    /// <summary>
    /// 实体版本号，由仓储在每次更新时递增。
    /// </summary>
    public int EntityVersion { get; set; }

    /// <summary>
    /// 创建一个新的仓库实例（工厂方法）。
    /// </summary>
    /// <param name="code">仓库业务编码。</param>
    /// <param name="name">仓库名称。</param>
    /// <returns>尚未写入数据库的新仓库实例。</returns>
    /// <remarks>主键与创建审计字段在仓储插入时补齐；TenantId 由构造函数按当前租户上下文自动写入。</remarks>
    public static Warehouse Create(string code, string name)
    {
        return new Warehouse { Code = code, Name = name };
    }

    /// <summary>
    /// 初始化仓库实例，并同时满足 SqlSugar 物化时的无参构造需求。
    /// </summary>
    public Warehouse()
    {
        // 与 ABP Entity 基类构造函数行为一致：按当前 ICurrentTenant 自动写入 TenantId。
        EntityHelper.TrySetTenantId(this);
    }

    /// <summary>
    /// 修改仓库名称并登记更名本地领域事件。
    /// </summary>
    /// <param name="name">新的仓库名称。</param>
    /// <remarks>本方法只修改内存状态并缓存事件，不直接执行 SQL；需随后调用仓储 UpdateAsync 写入数据库。</remarks>
    public void Rename(string name)
    {
        Name = name;
        AddLocalEvent(new WarehouseRenamedEvent(Id, name));
    }

    /// <summary>
    /// 将仓库创建领域事件加入本地事件缓冲区。
    /// </summary>
    /// <remarks>需在仓储 InsertAsync 之前调用，以便仓储收集领域事件时将其移交当前工作单元。</remarks>
    public void MarkCreatedEvent()
    {
        AddLocalEvent(new WarehouseCreatedEvent(Id, Code, Name));
    }

    /// <summary>
    /// 向聚合根添加一个本地领域事件并分配递增序号。
    /// </summary>
    /// <param name="eventData">领域事件数据对象。</param>
    public void AddLocalEvent(object eventData)
    {
        _localEvents.Add(new DomainEventRecord(eventData, EventOrderGenerator.GetNext()));
    }

    /// <summary>
    /// 向聚合根添加一个分布式领域事件并分配递增序号。
    /// </summary>
    /// <param name="eventData">要发往消息总线的分布式事件数据对象。</param>
    public void AddDistributedEvent(object eventData)
    {
        _distributedEvents.Add(new DomainEventRecord(eventData, EventOrderGenerator.GetNext()));
    }

    /// <summary>
    /// 获取当前缓冲的本地领域事件序列。
    /// </summary>
    /// <returns>尚未移交工作单元的本地领域事件记录。</returns>
    public IEnumerable<DomainEventRecord> GetLocalEvents() => _localEvents;

    /// <summary>
    /// 获取当前缓冲的分布式领域事件序列。
    /// </summary>
    /// <returns>尚未移交工作单元的分布式领域事件记录。</returns>
    public IEnumerable<DomainEventRecord> GetDistributedEvents() => _distributedEvents;

    /// <summary>
    /// 清空本地领域事件缓冲区（由仓储收集器移交事件后调用，防止重复发布）。
    /// </summary>
    public void ClearLocalEvents() => _localEvents.Clear();

    /// <summary>
    /// 清空分布式领域事件缓冲区（由仓储收集器移交事件后调用）。
    /// </summary>
    public void ClearDistributedEvents() => _distributedEvents.Clear();

    /// <summary>
    /// 获取实体的主键值数组。
    /// </summary>
    /// <returns>包含单个 <see cref="Id"/> 值的主键数组。</returns>
    public object?[] GetKeys() => new object?[] { Id };

    /// <summary>
    /// 获取用于日志与异常信息展示的字符串形式主键。
    /// </summary>
    /// <returns>主键 <see cref="Id"/> 的字符串表示。</returns>
    public string? GetObjectKey() => Id.ToString();
}

/// <summary>
/// 示例本地领域事件：仓库创建。
/// </summary>
/// <param name="WarehouseId">新建仓库的主键。</param>
/// <param name="Code">仓库业务编码。</param>
/// <param name="Name">仓库名称。</param>
public record WarehouseCreatedEvent(Guid WarehouseId, string Code, string Name);

/// <summary>
/// 示例本地领域事件：仓库更名。
/// </summary>
/// <param name="WarehouseId">发生更名的仓库主键。</param>
/// <param name="NewName">更名后的仓库名称。</param>
public record WarehouseRenamedEvent(Guid WarehouseId, string NewName);
