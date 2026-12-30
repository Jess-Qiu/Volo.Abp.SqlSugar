using System;
using SqlSugar;
using Volo.Abp.Auditing;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities;
using Volo.Abp.EventBus.Distributed;

namespace Volo.Abp.SqlSugar.DistributedEvents;

/// <summary>
/// Represents an incoming distributed event persisted in the SqlSugar inbox.
/// </summary>
[SqlSugarEventTable("EventInbox")]
[SugarIndex(
    "IX_AbpEventInbox_Status_CreationTime",
    nameof(Status),
    OrderByType.Asc,
    nameof(CreationTime),
    OrderByType.Asc
)]
[SugarIndex("IX_AbpEventInbox_MessageId", nameof(MessageId), OrderByType.Asc)]
public class IncomingEventRecord
    : BasicAggregateRoot<Guid>,
        IIncomingEventInfo,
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
    [SugarColumn(IsNullable = false)]
    public string MessageId { get; private set; } = default!;

    /// <inheritdoc />
    [SugarColumn(IsNullable = false, Length = 256)]
    public string EventName { get; private set; } = default!;

    /// <inheritdoc />
    [SugarColumn(IsNullable = false)]
    public byte[] EventData { get; private set; } = default!;

    /// <inheritdoc />
    [SugarColumn(IsNullable = false)]
    public DateTime CreationTime { get; private set; }

    /// <inheritdoc />
    [SugarColumn(IsNullable = false)]
    public IncomingEventStatus Status { get; set; } = IncomingEventStatus.Pending;

    /// <inheritdoc />
    [SugarColumn(IsNullable = true)]
    public DateTime? HandledTime { get; set; }

    /// <inheritdoc />
    [SugarColumn(IsNullable = false)]
    public int RetryCount { get; set; }

    /// <inheritdoc />
    [SugarColumn(IsNullable = true)]
    public DateTime? NextRetryTime { get; set; }

    /// <summary>
    /// Initializes an empty record for SqlSugar materialization.
    /// </summary>
    public IncomingEventRecord()
    {
        ExtraProperties = new ExtraPropertyDictionary();
        this.SetDefaultsForExtraProperties();
    }

    /// <summary>
    /// Initializes a record from an incoming event.
    /// </summary>
    public IncomingEventRecord(IncomingEventInfo eventInfo)
        : base(eventInfo.Id)
    {
        MessageId = eventInfo.MessageId;
        EventName = eventInfo.EventName;
        EventData = eventInfo.EventData;
        CreationTime = eventInfo.CreationTime;
        Status = eventInfo.Status;
        HandledTime = eventInfo.HandledTime;
        RetryCount = eventInfo.RetryCount;
        NextRetryTime = eventInfo.NextRetryTime;

        ExtraProperties = new ExtraPropertyDictionary();
        this.SetDefaultsForExtraProperties();
        foreach (var property in eventInfo.ExtraProperties)
        {
            this.SetProperty(property.Key, property.Value);
        }
    }

    /// <summary>
    /// Converts this persistence record back to an incoming event.
    /// </summary>
    public IncomingEventInfo ToIncomingEventInfo()
    {
        var info = new IncomingEventInfo(
            Id,
            MessageId,
            EventName,
            EventData,
            CreationTime,
            Status,
            HandledTime,
            RetryCount,
            NextRetryTime
        );

        foreach (var property in ExtraProperties)
        {
            info.SetProperty(property.Key, property.Value);
        }

        return info;
    }

    /// <summary>
    /// Marks this event as processed.
    /// </summary>
    public void MarkAsProcessed(DateTime processedTime)
    {
        Status = IncomingEventStatus.Processed;
        HandledTime = processedTime;
    }

    /// <summary>
    /// Marks this event as discarded.
    /// </summary>
    public void MarkAsDiscarded(DateTime discardedTime)
    {
        Status = IncomingEventStatus.Discarded;
        HandledTime = discardedTime;
    }

    /// <summary>
    /// Schedules another processing attempt.
    /// </summary>
    public void RetryLater(int retryCount, DateTime nextRetryTime)
    {
        Status = IncomingEventStatus.Pending;
        NextRetryTime = nextRetryTime;
        RetryCount = retryCount;
    }
}
