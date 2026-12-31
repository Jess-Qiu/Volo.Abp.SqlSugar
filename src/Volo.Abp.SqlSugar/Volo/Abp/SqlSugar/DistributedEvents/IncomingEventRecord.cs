using System;
using SqlSugar;
using Volo.Abp.Auditing;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities;
using Volo.Abp.EventBus.Distributed;

namespace Volo.Abp.SqlSugar.DistributedEvents;

/// <summary>
/// 持久化在 SqlSugar Inbox 中的已接收分布式事件记录实体，对应数据库表 <c>AbpEventInbox</c>
/// （表前缀取自 <c>AbpCommonDbProperties.DbTablePrefix</c>，可附加架构名），主键为 <c>Id</c>（<c>Guid</c>）。
/// </summary>
/// <remarks>
/// 建有以 <c>Status</c>、<c>CreationTime</c> 为序的复合索引与 <c>MessageId</c> 索引，分别服务于待处理事件轮询与消息幂等查询。
/// </remarks>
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
    /// 获取或设置事件名称的最大长度（默认 256）。该成员为静态配置属性，不属于实例数据，
    /// 通过 <c>SugarColumn(IsIgnore = true)</c> 跳过 SqlSugar CodeFirst 列映射，避免被误建为表列。
    /// </summary>
    [SugarColumn(IsIgnore = true)]
    public static int MaxEventNameLength { get; set; } = 256;

    /// <summary>
    /// 获取或设置记录主键（沿用事件 Id），对应 Inbox 表的主键列。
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
    /// 获取消息唯一标识 <c>MessageId</c>，用于消费端按消息去重（幂等校验）。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public string MessageId { get; private set; } = default!;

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
    /// 获取事件创建时间，用于待处理事件排序及过期记录清理判断。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public DateTime CreationTime { get; private set; }

    /// <summary>
    /// 获取或设置处理状态（待处理 <c>Pending</c>、已处理 <c>Processed</c> 或已丢弃 <c>Discarded</c>），默认待处理。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public IncomingEventStatus Status { get; set; } = IncomingEventStatus.Pending;

    /// <summary>
    /// 获取或设置处理完成或丢弃的时间，未处理完成时为 <c>null</c>。
    /// </summary>
    [SugarColumn(IsNullable = true)]
    public DateTime? HandledTime { get; set; }

    /// <summary>
    /// 获取或设置已重试次数，初始值为 0。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public int RetryCount { get; set; }

    /// <summary>
    /// 获取或设置下次允许重试的时间，为 <c>null</c> 表示无需等待可立即重试。
    /// </summary>
    [SugarColumn(IsNullable = true)]
    public DateTime? NextRetryTime { get; set; }

    /// <summary>
    /// 初始化空实例，供 SqlSugar 查询物化使用。
    /// </summary>
    public IncomingEventRecord()
    {
        ExtraProperties = new ExtraPropertyDictionary();
        this.SetDefaultsForExtraProperties();
    }

    /// <summary>
    /// 根据已接收事件信息初始化 Inbox 持久化记录。
    /// </summary>
    /// <param name="eventInfo">包含消息标识、事件负载、处理状态及重试信息的源事件信息。</param>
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
    /// 将当前持久化记录转换回分布式事件总线使用的已接收事件对象。
    /// </summary>
    /// <returns>包含完整处理状态、重试信息及扩展属性的 <see cref="IncomingEventInfo"/> 实例。</returns>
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
    /// 将当前事件标记为已处理（<c>Processed</c>）并记录处理时间。
    /// </summary>
    /// <param name="processedTime">事件处理完成的时间。</param>
    public void MarkAsProcessed(DateTime processedTime)
    {
        Status = IncomingEventStatus.Processed;
        HandledTime = processedTime;
    }

    /// <summary>
    /// 将当前事件标记为已丢弃（<c>Discarded</c>）并记录丢弃时间。
    /// </summary>
    /// <param name="discardedTime">事件被丢弃的时间。</param>
    public void MarkAsDiscarded(DateTime discardedTime)
    {
        Status = IncomingEventStatus.Discarded;
        HandledTime = discardedTime;
    }

    /// <summary>
    /// 将事件状态重置为待处理并安排下一次重试。
    /// </summary>
    /// <param name="retryCount">更新后的重试次数。</param>
    /// <param name="nextRetryTime">下次重试的时间。</param>
    public void RetryLater(int retryCount, DateTime nextRetryTime)
    {
        Status = IncomingEventStatus.Pending;
        NextRetryTime = nextRetryTime;
        RetryCount = retryCount;
    }
}
