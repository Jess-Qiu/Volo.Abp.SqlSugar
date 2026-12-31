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
/// 基于 SqlSugar 数据库上下文存储待发送分布式事件的 Outbox 实现。
/// </summary>
/// <typeparam name="TDbContext">提供 Outbox 表查询能力的数据库上下文类型，必须实现 <see cref="IHasSqlSugarEventOutbox"/>。</typeparam>
/// <remarks>
/// 写操作直接执行 SQL 并加入当前工作单元（UOW）事务，不依赖 ChangeTracker。
/// </remarks>
public class SqlSugarDbContextEventOutbox<TDbContext> : IEventOutbox
    where TDbContext : class, IAbpSqlSugarDbContext, IHasSqlSugarEventOutbox
{
    // 分批删除的单批最大主键数量，避免单条 SQL 的 IN 参数过多。
    private const int DeleteBatchSize = 500;

    /// <summary>
    /// 获取当前工作单元的数据库上下文提供器。
    /// </summary>
    protected ISqlSugarDbContextProvider<TDbContext> DbContextProvider { get; }

    /// <summary>
    /// 初始化 <see cref="SqlSugarDbContextEventOutbox{TDbContext}"/> 类的新实例。
    /// </summary>
    /// <param name="dbContextProvider">当前工作单元的数据库上下文提供器。</param>
    public SqlSugarDbContextEventOutbox(ISqlSugarDbContextProvider<TDbContext> dbContextProvider)
    {
        DbContextProvider = dbContextProvider;
    }

    /// <inheritdoc />
    [UnitOfWork]
    public virtual async Task EnqueueAsync(OutgoingEventInfo outgoingEvent)
    {
        var dbContext = await DbContextProvider.GetDbContextAsync();
        // 事件负载已由上游序列化为字节数组，此处连同事件名称、事件 Id（主键）、创建时间直接落库。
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

        // 将面向 IOutgoingEventInfo 的过滤表达式转换为持久化实体 OutgoingEventRecord 的表达式以便翻译为 SQL。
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

        // 按创建时间升序取出最多 maxCount 条最早入队的待发送事件，保证先进先出。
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

        // 每批最多 DeleteBatchSize 个主键分批执行删除，已发布成功的 Outbox 记录由此确认清除。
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
