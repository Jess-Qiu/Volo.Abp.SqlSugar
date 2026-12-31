using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Volo.Abp.EventBus.Distributed;
using Volo.Abp.Timing;
using Volo.Abp.Uow;

namespace Volo.Abp.SqlSugar.DistributedEvents;

/// <summary>
/// 基于 SqlSugar 数据库上下文存储已接收分布式事件的 Inbox 实现。
/// </summary>
/// <typeparam name="TDbContext">提供 Inbox 表查询能力的数据库上下文类型，必须实现 <see cref="IHasSqlSugarEventInbox"/>。</typeparam>
/// <remarks>
/// 事件处理状态在 <c>Pending</c>（待处理）、<c>Processed</c>（已处理）与 <c>Discarded</c>（已丢弃）之间流转，
/// 状态与时间戳更新均直接执行 SQL 并加入当前工作单元（UOW）事务。
/// </remarks>
public class SqlSugarDbContextEventInbox<TDbContext> : IEventInbox
    where TDbContext : class, IAbpSqlSugarDbContext, IHasSqlSugarEventInbox
{
    /// <summary>
    /// 获取当前工作单元的数据库上下文提供器。
    /// </summary>
    protected ISqlSugarDbContextProvider<TDbContext> DbContextProvider { get; }

    /// <summary>
    /// 获取分布式事件箱（Event Box）配置项。
    /// </summary>
    protected AbpEventBusBoxesOptions EventBusBoxesOptions { get; }

    /// <summary>
    /// 获取用于记录 Inbox 处理时间戳的时钟服务。
    /// </summary>
    protected IClock Clock { get; }

    /// <summary>
    /// 初始化 <see cref="SqlSugarDbContextEventInbox{TDbContext}"/> 类的新实例。
    /// </summary>
    /// <param name="dbContextProvider">当前工作单元的数据库上下文提供器。</param>
    /// <param name="clock">用于获取处理时间与重试时间的时钟服务。</param>
    /// <param name="eventBusBoxesOptions">分布式事件箱配置选项，提供已处理事件的保留时长等设置。</param>
    public SqlSugarDbContextEventInbox(
        ISqlSugarDbContextProvider<TDbContext> dbContextProvider,
        IClock clock,
        IOptions<AbpEventBusBoxesOptions> eventBusBoxesOptions
    )
    {
        DbContextProvider = dbContextProvider;
        Clock = clock;
        EventBusBoxesOptions = eventBusBoxesOptions.Value;
    }

    /// <inheritdoc />
    [UnitOfWork]
    public virtual async Task EnqueueAsync(IncomingEventInfo incomingEvent)
    {
        var dbContext = await DbContextProvider.GetDbContextAsync();
        // 按主键 Id 插入新接收的事件记录，持久化 MessageId、序列化负载、初始处理状态与重试信息；
        // 调用方应先通过 ExistsByMessageIdAsync 去重，避免重复消费。
        await dbContext
            .Client.Insertable(new IncomingEventRecord(incomingEvent))
            .ExecuteCommandAsync();
    }

    /// <inheritdoc />
    [UnitOfWork]
    public virtual async Task<List<IncomingEventInfo>> GetWaitingEventsAsync(
        int maxCount,
        Expression<Func<IIncomingEventInfo, bool>>? filter = null,
        CancellationToken cancellationToken = default
    )
    {
        var dbContext = await DbContextProvider.GetDbContextAsync();

        // 将面向 IIncomingEventInfo 的过滤表达式转换为持久化实体 IncomingEventRecord 的表达式以便翻译为 SQL。
        Expression<Func<IncomingEventRecord, bool>>? transformedFilter = null;
        if (filter != null)
        {
            transformedFilter = InboxOutboxFilterExpressionTransformer.Transform<
                IIncomingEventInfo,
                IncomingEventRecord
            >(filter);
        }

        // 仅筛选待处理（Pending）且已到下次重试时间（NextRetryTime 为空或不晚于当前时间）的事件。
        var now = Clock.Now;
        var query = dbContext
            .IncomingEvents.Where(x => x.Status == IncomingEventStatus.Pending)
            .Where(x => x.NextRetryTime == null || x.NextRetryTime <= now);

        if (transformedFilter != null)
        {
            query = query.Where(transformedFilter);
        }

        // 按创建时间升序最多取 maxCount 条，保证较早接收的事件优先处理。
        var incomingEventRecords = await query
            .OrderBy(x => x.CreationTime)
            .Take(maxCount)
            .ToListAsync(cancellationToken);

        return incomingEventRecords.Select(x => x.ToIncomingEventInfo()).ToList();
    }

    /// <inheritdoc />
    [UnitOfWork]
    public virtual async Task MarkAsProcessedAsync(Guid id)
    {
        var dbContext = await DbContextProvider.GetDbContextAsync();
        // 状态流转为已处理（Processed）并持久化处理完成时间 HandledTime，后续不再被取出重试。
        var now = Clock.Now;

        await dbContext
            .Client.Updateable<IncomingEventRecord>()
            .SetColumns(x => x.Status, IncomingEventStatus.Processed)
            .SetColumns(x => x.HandledTime, now)
            .Where(x => x.Id == id)
            .ExecuteCommandAsync();
    }

    /// <inheritdoc />
    [UnitOfWork]
    public virtual async Task RetryLaterAsync(Guid id, int retryCount, DateTime? nextRetryTime)
    {
        var dbContext = await DbContextProvider.GetDbContextAsync();
        // 重置回待处理（Pending）状态，更新重试次数与下次重试时间（为 null 时可立即再次取出）。

        await dbContext
            .Client.Updateable<IncomingEventRecord>()
            .SetColumns(x => x.RetryCount, retryCount)
            .SetColumns(x => x.NextRetryTime, nextRetryTime)
            .SetColumns(x => x.Status, IncomingEventStatus.Pending)
            .Where(x => x.Id == id)
            .ExecuteCommandAsync();
    }

    /// <inheritdoc />
    [UnitOfWork]
    public virtual async Task MarkAsDiscardAsync(Guid id)
    {
        var dbContext = await DbContextProvider.GetDbContextAsync();
        // 状态流转为已丢弃（Discarded）并记录处理时间，放弃后续重试，仅等待定期清理删除。
        var now = Clock.Now;

        await dbContext
            .Client.Updateable<IncomingEventRecord>()
            .SetColumns(x => x.Status, IncomingEventStatus.Discarded)
            .SetColumns(x => x.HandledTime, now)
            .Where(x => x.Id == id)
            .ExecuteCommandAsync();
    }

    /// <inheritdoc />
    [UnitOfWork]
    public virtual async Task<bool> ExistsByMessageIdAsync(string messageId)
    {
        var dbContext = await DbContextProvider.GetDbContextAsync();
        return await dbContext.IncomingEvents.AnyAsync(x => x.MessageId == messageId);
    }

    /// <inheritdoc />
    [UnitOfWork]
    public virtual async Task DeleteOldEventsAsync()
    {
        var dbContext = await DbContextProvider.GetDbContextAsync();
        // 以 CreationTime 早于「当前时间 - 保留时长」且已处于终态（Processed 或 Discarded）的记录为清理目标。
        var timeToKeepEvents =
            Clock.Now - EventBusBoxesOptions.WaitTimeToDeleteProcessedInboxEvents;

        await dbContext
            .Client.Deleteable<IncomingEventRecord>()
            .Where(x =>
                (
                    x.Status == IncomingEventStatus.Processed
                    || x.Status == IncomingEventStatus.Discarded
                )
                && x.CreationTime < timeToKeepEvents
            )
            .ExecuteCommandAsync();
    }
}
