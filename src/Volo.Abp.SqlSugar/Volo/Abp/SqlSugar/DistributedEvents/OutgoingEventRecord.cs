using System;
using SqlSugar;
using Volo.Abp.Auditing;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities;
using Volo.Abp.EventBus.Distributed;

namespace Volo.Abp.SqlSugar.DistributedEvents;

/// <summary>
/// 持久化在 SqlSugar Outbox 中的待发送分布式事件记录实体，对应数据库表 <c>AbpEventOutbox</c>
/// （表前缀取自 <c>AbpCommonDbProperties.DbTablePrefix</c>，可附加架构名），主键为 <c>Id</c>（<c>Guid</c>）。
/// </summary>
[SqlSugarEventTable("EventOutbox")]
[SugarIndex("IX_AbpEventOutbox_CreationTime", nameof(CreationTime), OrderByType.Asc)]
public class OutgoingEventRecord
    : BasicAggregateRoot<Guid>,
        IOutgoingEventInfo,
        IHasExtraProperties,
        IHasCreationTime
{
    /// <summary>
    /// 获取或设置事件名称的最大长度（默认 256）。该成员为静态配置属性，不属于实例数据，
    /// 通过 <c>SugarColumn(IsIgnore = true)</c> 跳过 SqlSugar CodeFirst 列映射，避免被误建为表列。
    /// </summary>
    [SugarColumn(IsIgnore = true)]
    public static int MaxEventNameLength { get; set; } = 256;

    /// <summary>
    /// 获取或设置记录主键（沿用事件 Id），对应 Outbox 表的主键列。
    /// </summary>
    [SugarColumn(IsPrimaryKey = true, IsNullable = false)]
    public override Guid Id
    {
        get => base.Id;
        protected set => base.Id = value;
    }

    /// <summary>
    /// 获取额外属性字典，以 JSON 列形式持久化扩展属性。
    /// </summary>
    [SugarColumn(IsJson = true, IsNullable = false)]
    public ExtraPropertyDictionary ExtraProperties { get; private set; }

    /// <summary>
    /// 获取事件名称（事件类型标识名），存储为非空、长度 256 的列。
    /// </summary>
    [SugarColumn(IsNullable = false, Length = 256)]
    public string EventName { get; private set; } = default!;

    /// <summary>
    /// 获取已序列化的事件负载字节数组，以二进制列存储。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public byte[] EventData { get; private set; } = default!;

    /// <summary>
    /// 获取事件创建时间，用于查询待发送事件时按时间升序排列。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public DateTime CreationTime { get; private set; }

    /// <summary>
    /// 初始化空实例，供 SqlSugar 查询物化使用。
    /// </summary>
    public OutgoingEventRecord()
    {
        ExtraProperties = new ExtraPropertyDictionary();
        this.SetDefaultsForExtraProperties();
    }

    /// <summary>
    /// 根据待发送事件信息初始化 Outbox 持久化记录。
    /// </summary>
    /// <param name="eventInfo">包含事件 Id、事件名称、已序列化负载及创建时间的源事件信息。</param>
    public OutgoingEventRecord(OutgoingEventInfo eventInfo)
        : base(eventInfo.Id)
    {
        EventName = eventInfo.EventName;
        EventData = eventInfo.EventData;
        CreationTime = eventInfo.CreationTime;

        // 先写入默认扩展属性，再用事件携带的额外属性覆盖同名项。
        ExtraProperties = new ExtraPropertyDictionary();
        this.SetDefaultsForExtraProperties();
        foreach (var property in eventInfo.ExtraProperties)
        {
            this.SetProperty(property.Key, property.Value);
        }
    }

    /// <summary>
    /// 将当前持久化记录转换回分布式事件总线使用的待发送事件对象。
    /// </summary>
    /// <returns>包含主键、事件名称、事件负载、创建时间及扩展属性的 <see cref="OutgoingEventInfo"/> 实例。</returns>
    public OutgoingEventInfo ToOutgoingEventInfo()
    {
        var info = new OutgoingEventInfo(Id, EventName, EventData, CreationTime);

        foreach (var property in ExtraProperties)
        {
            info.SetProperty(property.Key, property.Value);
        }

        return info;
    }
}

/// <summary>
/// 在 SqlSugar 读取表特性时解析 ABP 通用表前缀与架构名的表特性。
/// 特性构造函数参数本身无法直接包含可变的 ABP 配置值，因此在此动态拼接完整表名。
/// </summary>
internal sealed class SqlSugarEventTableAttribute : SugarTable
{
    /// <summary>
    /// 使用未加前缀的逻辑表名初始化表特性。
    /// </summary>
    /// <param name="tableName">逻辑表名（如 <c>EventOutbox</c> 或 <c>EventInbox</c>）。</param>
    public SqlSugarEventTableAttribute(string tableName)
        : base(GetFullTableName(tableName)) { }

    // 拼接 AbpCommonDbProperties.DbTablePrefix 前缀；配置了 DbSchema 时拼为「架构名.表名」，否则仅用表名。
    private static string GetFullTableName(string tableName)
    {
        var prefixedTableName = AbpCommonDbProperties.DbTablePrefix + tableName;
        return string.IsNullOrWhiteSpace(AbpCommonDbProperties.DbSchema)
            ? prefixedTableName
            : AbpCommonDbProperties.DbSchema + "." + prefixedTableName;
    }
}
