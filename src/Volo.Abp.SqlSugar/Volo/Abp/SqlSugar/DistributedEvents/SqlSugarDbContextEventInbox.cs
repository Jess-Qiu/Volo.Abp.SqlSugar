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
/// Stores incoming distributed events in a SqlSugar database context.
/// </summary>
public class SqlSugarDbContextEventInbox<TDbContext> : IEventInbox
    where TDbContext : class, IAbpSqlSugarDbContext, IHasSqlSugarEventInbox
{
    /// <summary>
    /// Gets the current unit of work's database context provider.
    /// </summary>
    protected ISqlSugarDbContextProvider<TDbContext> DbContextProvider { get; }

    /// <summary>
    /// Gets the distributed event box options.
    /// </summary>
    protected AbpEventBusBoxesOptions EventBusBoxesOptions { get; }

    /// <summary>
    /// Gets the clock used for inbox processing timestamps.
    /// </summary>
    protected IClock Clock { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="SqlSugarDbContextEventInbox{TDbContext}"/> class.
    /// </summary>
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

        Expression<Func<IncomingEventRecord, bool>>? transformedFilter = null;
        if (filter != null)
        {
            transformedFilter = InboxOutboxFilterExpressionTransformer.Transform<
                IIncomingEventInfo,
                IncomingEventRecord
            >(filter);
        }

        var now = Clock.Now;
        var query = dbContext
            .IncomingEvents.Where(x => x.Status == IncomingEventStatus.Pending)
            .Where(x => x.NextRetryTime == null || x.NextRetryTime <= now);

        if (transformedFilter != null)
        {
            query = query.Where(transformedFilter);
        }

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
