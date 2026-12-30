using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using Volo.Abp.EventBus.Distributed;
using Volo.Abp.Uow;

namespace Volo.Abp.SqlSugar.DistributedEvents;

/// <summary>
/// Stores outgoing distributed events in a SqlSugar database context.
/// </summary>
public class SqlSugarDbContextEventOutbox<TDbContext> : IEventOutbox
    where TDbContext : class, IAbpSqlSugarDbContext, IHasSqlSugarEventOutbox
{
    private const int DeleteBatchSize = 500;

    /// <summary>
    /// Gets the current unit of work's database context provider.
    /// </summary>
    protected ISqlSugarDbContextProvider<TDbContext> DbContextProvider { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="SqlSugarDbContextEventOutbox{TDbContext}"/> class.
    /// </summary>
    public SqlSugarDbContextEventOutbox(ISqlSugarDbContextProvider<TDbContext> dbContextProvider)
    {
        DbContextProvider = dbContextProvider;
    }

    /// <inheritdoc />
    [UnitOfWork]
    public virtual async Task EnqueueAsync(OutgoingEventInfo outgoingEvent)
    {
        var dbContext = await DbContextProvider.GetDbContextAsync();
        await dbContext
            .Client.Insertable(new OutgoingEventRecord(outgoingEvent))
            .ExecuteCommandAsync();
    }

    /// <inheritdoc />
    [UnitOfWork]
    public virtual async Task<List<OutgoingEventInfo>> GetWaitingEventsAsync(
        int maxCount,
        Expression<Func<IOutgoingEventInfo, bool>>? filter = null,
        CancellationToken cancellationToken = default
    )
    {
        var dbContext = await DbContextProvider.GetDbContextAsync();

        Expression<Func<OutgoingEventRecord, bool>>? transformedFilter = null;
        if (filter != null)
        {
            transformedFilter = InboxOutboxFilterExpressionTransformer.Transform<
                IOutgoingEventInfo,
                OutgoingEventRecord
            >(filter);
        }

        var query = dbContext.OutgoingEvents;
        if (transformedFilter != null)
        {
            query = query.Where(transformedFilter);
        }

        var outgoingEventRecords = await query
            .OrderBy(x => x.CreationTime)
            .Take(maxCount)
            .ToListAsync(cancellationToken);

        return outgoingEventRecords.Select(x => x.ToOutgoingEventInfo()).ToList();
    }

    /// <inheritdoc />
    [UnitOfWork]
    public virtual async Task DeleteAsync(Guid id)
    {
        var dbContext = await DbContextProvider.GetDbContextAsync();
        await dbContext
            .Client.Deleteable<OutgoingEventRecord>()
            .Where(x => x.Id == id)
            .ExecuteCommandAsync();
    }

    /// <inheritdoc />
    [UnitOfWork]
    public virtual async Task DeleteManyAsync(IEnumerable<Guid> ids)
    {
        var dbContext = await DbContextProvider.GetDbContextAsync();
        var idList = ids.ToList();

        for (var skip = 0; skip < idList.Count; skip += DeleteBatchSize)
        {
            var batch = idList.Skip(skip).Take(DeleteBatchSize).ToArray();
            await dbContext
                .Client.Deleteable<OutgoingEventRecord>()
                .Where(x => batch.Contains(x.Id))
                .ExecuteCommandAsync();
        }
    }
}
