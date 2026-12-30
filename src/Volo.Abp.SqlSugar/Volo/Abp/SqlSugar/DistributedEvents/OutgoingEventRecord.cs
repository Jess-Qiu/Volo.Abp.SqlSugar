using System;
using SqlSugar;
using Volo.Abp.Auditing;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities;
using Volo.Abp.EventBus.Distributed;

namespace Volo.Abp.SqlSugar.DistributedEvents;

/// <summary>
/// Represents an outgoing distributed event persisted in the SqlSugar outbox.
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
    /// Gets or sets the maximum event name length.
    /// </summary>
    [SugarColumn(IsIgnore = true)]
    public static int MaxEventNameLength { get; set; } = 256;

    /// <inheritdoc />
    [SugarColumn(IsPrimaryKey = true, IsNullable = false)]
    public override Guid Id
    {
        get => base.Id;
        protected set => base.Id = value;
    }

    /// <inheritdoc />
    [SugarColumn(IsJson = true, IsNullable = false)]
    public ExtraPropertyDictionary ExtraProperties { get; private set; }

    /// <inheritdoc />
    [SugarColumn(IsNullable = false, Length = 256)]
    public string EventName { get; private set; } = default!;

    /// <inheritdoc />
    [SugarColumn(IsNullable = false)]
    public byte[] EventData { get; private set; } = default!;

    /// <inheritdoc />
    [SugarColumn(IsNullable = false)]
    public DateTime CreationTime { get; private set; }

    /// <summary>
    /// Initializes an empty record for SqlSugar materialization.
    /// </summary>
    public OutgoingEventRecord()
    {
        ExtraProperties = new ExtraPropertyDictionary();
        this.SetDefaultsForExtraProperties();
    }

    /// <summary>
    /// Initializes a record from an outgoing event.
    /// </summary>
    public OutgoingEventRecord(OutgoingEventInfo eventInfo)
        : base(eventInfo.Id)
    {
        EventName = eventInfo.EventName;
        EventData = eventInfo.EventData;
        CreationTime = eventInfo.CreationTime;

        ExtraProperties = new ExtraPropertyDictionary();
        this.SetDefaultsForExtraProperties();
        foreach (var property in eventInfo.ExtraProperties)
        {
            this.SetProperty(property.Key, property.Value);
        }
    }

    /// <summary>
    /// Converts this persistence record back to an outgoing event.
    /// </summary>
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
/// Resolves the common ABP table prefix and schema when SqlSugar reads the attribute.
/// Attribute constructor arguments cannot themselves contain mutable ABP configuration values.
/// </summary>
internal sealed class SqlSugarEventTableAttribute : SugarTable
{
    public SqlSugarEventTableAttribute(string tableName)
        : base(GetFullTableName(tableName)) { }

    private static string GetFullTableName(string tableName)
    {
        var prefixedTableName = AbpCommonDbProperties.DbTablePrefix + tableName;
        return string.IsNullOrWhiteSpace(AbpCommonDbProperties.DbSchema)
            ? prefixedTableName
            : AbpCommonDbProperties.DbSchema + "." + prefixedTableName;
    }
}
