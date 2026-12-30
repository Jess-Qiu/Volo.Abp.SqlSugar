using SqlSugar;

namespace Volo.Abp.SqlSugar.DistributedEvents;

/// <summary>
/// Implemented by a SqlSugar database context that stores outgoing distributed events.
/// </summary>
public interface IHasSqlSugarEventOutbox : IAbpSqlSugarDbContext
{
    /// <summary>
    /// Gets a query over the outgoing event records in the current unit of work.
    /// </summary>
    ISugarQueryable<OutgoingEventRecord> OutgoingEvents => Client.Queryable<OutgoingEventRecord>();
}
