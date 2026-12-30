using SqlSugar;

namespace Volo.Abp.SqlSugar.DistributedEvents;

/// <summary>
/// Implemented by a SqlSugar database context that stores incoming distributed events.
/// </summary>
public interface IHasSqlSugarEventInbox : IAbpSqlSugarDbContext
{
    /// <summary>
    /// Gets a query over the incoming event records in the current unit of work.
    /// </summary>
    ISugarQueryable<IncomingEventRecord> IncomingEvents => Client.Queryable<IncomingEventRecord>();
}
